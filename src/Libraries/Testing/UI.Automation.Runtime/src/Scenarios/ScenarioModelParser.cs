using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Scenarios;

// Reads one file of JSON models (see ScenarioModels) and collects every problem before it throws. The descriptors of a
// variant: $name (required; lowercase words joined by hyphens, at most 40 characters, unique in the method), $case (a
// positive integer or a non-empty string, a case link without a system), $labels (unique, non-empty strings that are no
// category of AutomationCategories) and $skip (a non-empty reason). Any other key that starts with $ is a problem, and
// so is a key twice in any object of the file; the other keys of a variant are its model, which is not checked here.
// A method's value is the array of its variants, or an object with $variants, that array, and $shared, the model keys
// every variant starts from: a variant's own key replaces a shared key whole, at the top level only.
internal sealed partial class ScenarioModelParser(string source)
{
    private const int MaxNameLength = 40;
    private const string NameKey = "$name";
    private const string CaseKey = "$case";
    private const string LabelsKey = "$labels";
    private const string SkipKey = "$skip";
    private const string SharedKey = "$shared";
    private const string VariantsKey = "$variants";
    private const int MaxShownLength = 40;

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // A property with one of these is written ['name'] in a JSON path, as System.Text.Json writes it.
    private static readonly SearchValues<char> PathSpecialCharacters = SearchValues.Create(".'/\"[]() \t\n\r\f\b\\\u0085\u2028\u2029");

    private readonly List<string> problems = [];

    public ScenarioModelFile Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw new ScenarioModelException([$"{source}: not valid JSON: {exception.Message}"], exception);
        }

        var methods = new List<string>();
        var variants = new Dictionary<string, IReadOnlyList<ScenarioVariant>>(StringComparer.Ordinal);
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{source}: the root must be an object keyed by the names of test methods, not {Show(root)}.");
            }
            else
            {
                foreach (var method in Distinct(root, source, name => name))
                {
                    methods.Add(method.Name);
                    variants[method.Name] = ReadMethod(method.Name, method.Value);
                }

                if (methods.Count == 0)
                {
                    problems.Add($"{source}: the root object names no test method.");
                }
            }
        }

        if (problems.Count > 0)
        {
            throw new ScenarioModelException(problems);
        }

        return new ScenarioModelFile(source, methods, variants);
    }

    // "$.kind", or "$['odd key']" for a name with a character of PathSpecialCharacters.
    internal static string Child(string path, string name)
    {
        return name.AsSpan().ContainsAny(PathSpecialCharacters) ? $"{path}['{name}']" : $"{path}.{name}";
    }

    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private static bool IsDescriptor(string key)
    {
        return key is NameKey or CaseKey or LabelsKey or SkipKey;
    }

    // The categories whose attributes do more than add a category, and which the method's attributes decide for all its
    // variants.
    private static bool IsReserved(string label)
    {
        return string.Equals(label, AutomationCategories.Elementary, StringComparison.OrdinalIgnoreCase)
            || string.Equals(label, AutomationCategories.Serial, StringComparison.OrdinalIgnoreCase)
            || string.Equals(label, AutomationCategories.Maintenance, StringComparison.OrdinalIgnoreCase)
            || label.StartsWith(AutomationCategories.AreaPrefix, StringComparison.OrdinalIgnoreCase);
    }

    // A value as a problem names it: the text of a scalar, the kind of an object or an array.
    private static string Show(JsonElement element)
    {
        var text = element.ValueKind switch
        {
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "an array",
            _ => element.GetRawText(),
        };

        return text.Length > MaxShownLength ? $"{text[..(MaxShownLength - 1)]}…" : text;
    }

    // The merged model: the shared keys in their order, each replaced by the variant's key of the same name, then the
    // variant's other model keys in their order.
    private static JsonElement ModelOf(IReadOnlyList<JsonProperty> shared, IEnumerable<JsonProperty> properties)
    {
        var own = properties.Where(property => !property.Name.StartsWith('$')).ToList();
        var overrides = own.ToDictionary(property => property.Name, StringComparer.Ordinal);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in shared)
            {
                (overrides.TryGetValue(property.Name, out var replaced) ? replaced : property).WriteTo(writer);
            }

            var sharedNames = shared.Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var property in own.Where(property => !sharedNames.Contains(property.Name)))
            {
                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using var model = JsonDocument.Parse(buffer.WrittenMemory);
        return model.RootElement.Clone();
    }

    private IReadOnlyList<ScenarioVariant> ReadMethod(string method, JsonElement value)
    {
        var location = $"{source}: {method}";
        JsonElement array;
        IReadOnlyList<JsonProperty> shared = [];
        if (value.ValueKind == JsonValueKind.Array)
        {
            array = value;
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            if (ReadShared(location, value, out shared) is not { } variants)
            {
                return [];
            }

            array = variants;
        }
        else
        {
            problems.Add($"{location}: the value must be an array of variants, or an object with $shared and $variants, not {Show(value)}.");
            return [];
        }

        if (array.GetArrayLength() == 0)
        {
            problems.Add($"{location}: the array of variants is empty.");
            return [];
        }

        var read = new List<ScenarioVariant>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (ReadVariant(method, index, item, shared, names) is { } variant)
            {
                read.Add(variant);
            }

            index++;
        }

        return read;
    }

    // The object form of a method: its $variants, the array that the variants are read from, or null when it is missing
    // or no array; shared, the model keys of a valid $shared (none when it is missing or wrong). Its problems are reported
    // once, not once per variant.
    private JsonElement? ReadShared(string location, JsonElement value, out IReadOnlyList<JsonProperty> shared)
    {
        shared = [];
        JsonElement? variants = null;
        var found = false;
        foreach (var property in Distinct(value, location, name => name))
        {
            switch (property.Name)
            {
                case SharedKey when property.Value.ValueKind != JsonValueKind.Object:
                    problems.Add($"{location}: $shared must be an object, not {Show(property.Value)}.");
                    break;
                case SharedKey:
                    shared = ReadSharedKeys(location, property.Value);
                    break;
                case VariantsKey:
                    found = true;
                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        variants = property.Value;
                    }
                    else
                    {
                        problems.Add($"{location}: $variants must be an array of variants, not {Show(property.Value)}.");
                    }

                    break;
                default:
                    problems.Add($"{location}: {property.Name} is not a key of a method; the keys are $shared and $variants.");
                    break;
            }
        }

        if (!found)
        {
            problems.Add($"{location}: $variants is missing.");
        }

        return variants;
    }

    // The keys of $shared, each named by its path below $shared ("$shared.configuration"); a $ key is a problem.
    private List<JsonProperty> ReadSharedKeys(string location, JsonElement value)
    {
        var keys = new List<JsonProperty>();
        foreach (var property in Distinct(value, location, key => Child(SharedKey, key)))
        {
            if (property.Name.StartsWith('$'))
            {
                problems.Add($"{location}: $shared: {property.Name} is a descriptor; $shared holds model keys only.");
                continue;
            }

            CheckRepeatedKeys(location, Child(SharedKey, property.Name), property.Value);
            keys.Add(property);
        }

        return keys;
    }

    private ScenarioVariant? ReadVariant(string method, int index, JsonElement element, IReadOnlyList<JsonProperty> shared, Dictionary<string, int> names)
    {
        var at = $"{source}: {method}[{index}]";
        if (element.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{at}: a variant must be an object, not {Show(element)}.");
            return null;
        }

        var before = problems.Count;
        var shownName = element.EnumerateObject()
            .Where(property => string.Equals(property.Name, NameKey, StringComparison.Ordinal) && property.Value.ValueKind == JsonValueKind.String)
            .Select(property => property.Value.GetString())
            .FirstOrDefault();
        var location = string.IsNullOrEmpty(shownName) ? at : $"{at} ({shownName})";

        // A descriptor is named as it is written; a key of the model by its path in the model, as Bind names it.
        var properties = Distinct(element, location, key => key.StartsWith('$') ? key : Child("$", key));
        var values = properties.ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);

        var name = ReadName(location, method, index, values, names);
        var link = values.TryGetValue(CaseKey, out var caseValue) ? ReadCase(location, caseValue) : null;
        var labels = values.TryGetValue(LabelsKey, out var labelsValue) ? ReadLabels(location, labelsValue) : [];
        var skip = values.TryGetValue(SkipKey, out var skipValue) ? ReadSkip(location, skipValue) : null;

        foreach (var property in properties)
        {
            if (!property.Name.StartsWith('$'))
            {
                CheckRepeatedKeys(location, Child("$", property.Name), property.Value);
            }
            else if (!IsDescriptor(property.Name))
            {
                problems.Add($"{location}: {property.Name} is not a descriptor; the descriptors are $name, $case, $labels and $skip.");
            }
        }

        // The models bind with names in any case, so a key that differs from a shared key only in case would bind twice.
        foreach (var property in properties.Where(property => !property.Name.StartsWith('$')))
        {
            var sharedName = shared.Select(key => key.Name).FirstOrDefault(key => !string.Equals(key, property.Name, StringComparison.Ordinal)
                && string.Equals(key, property.Name, StringComparison.OrdinalIgnoreCase));
            if (sharedName is not null)
            {
                problems.Add($"{location}: {property.Name} and the shared key {sharedName} differ only in case.");
            }
        }

        return name is null || problems.Count > before
            ? null
            : new ScenarioVariant(source, method, index, name, link, labels, skip, ModelOf(shared, properties));
    }

    private string? ReadName(string location, string method, int index, Dictionary<string, JsonElement> values, Dictionary<string, int> names)
    {
        if (!values.TryGetValue(NameKey, out var value))
        {
            problems.Add($"{location}: $name is missing.");
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            problems.Add($"{location}: $name must be a string, not {Show(value)}.");
            return null;
        }

        var name = value.GetString()!;
        var valid = true;
        if (!NamePattern().IsMatch(name))
        {
            problems.Add($"{location}: $name must be lowercase words joined by hyphens (^[a-z0-9]+(-[a-z0-9]+)*$), not {Show(value)}.");
            valid = false;
        }

        if (name.Length > MaxNameLength)
        {
            problems.Add($"{location}: $name has {name.Length} characters, at most {MaxNameLength}.");
            valid = false;
        }

        if (!valid)
        {
            return null;
        }

        if (names.TryGetValue(name, out var first))
        {
            problems.Add($"{location}: $name is the name of {method}[{first}] too; a name is unique in the method.");
            return null;
        }

        names[name] = index;
        return name;
    }

    private TestCaseLink? ReadCase(string location, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var id) && id > 0)
        {
            // In invariant digits, as TestCaseAttribute(long) writes the id.
            return new TestCaseLink(id.ToString(CultureInfo.InvariantCulture), null);
        }

        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text))
        {
            return new TestCaseLink(text, null);
        }

        problems.Add($"{location}: $case must be a positive integer or a non-empty string, not {Show(value)}.");
        return null;
    }

    private string[] ReadLabels(string location, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            problems.Add($"{location}: $labels must be an array of strings, not {Show(value)}.");
            return [];
        }

        var labels = new List<string>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            var label = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (string.IsNullOrWhiteSpace(label))
            {
                problems.Add($"{location}: $labels[{index}] must be a non-empty string, not {Show(item)}.");
            }
            else if (IsReserved(label))
            {
                problems.Add($"{location}: $labels[{index}] is {Show(item)}, a category of the framework ({AutomationCategories.Elementary}, {AutomationCategories.Serial}, {AutomationCategories.Maintenance}, {AutomationCategories.AreaPrefix}…) that the method's attributes decide for all its variants.");
            }
            else if (labels.Contains(label, StringComparer.OrdinalIgnoreCase))
            {
                problems.Add($"{location}: $labels[{index}] is {Show(item)}, a label of the variant already.");
            }
            else
            {
                labels.Add(label);
            }

            index++;
        }

        return [.. labels];
    }

    private string? ReadSkip(string location, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } reason && !string.IsNullOrWhiteSpace(reason))
        {
            return reason;
        }

        problems.Add($"{location}: $skip must be a non-empty string, the reason, not {Show(value)}.");
        return null;
    }

    // A key twice in an object of the model, at any depth.
    private void CheckRepeatedKeys(string location, string path, JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in Distinct(element, location, key => Child(path, key)))
            {
                CheckRepeatedKeys(location, Child(path, property.Name), property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                CheckRepeatedKeys(location, $"{path}[{index}]", item);
                index++;
            }
        }
    }

    // The first property of each name, in the order of the object; a name written more than once is a problem, once.
    private List<JsonProperty> Distinct(JsonElement element, string location, Func<string, string> pathOf)
    {
        var distinct = new List<JsonProperty>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (seen.Add(property.Name))
            {
                distinct.Add(property);
            }
            else if (repeated.Add(property.Name))
            {
                problems.Add($"{location}: {pathOf(property.Name)}: the key appears more than once.");
            }
        }

        return distinct;
    }
}
