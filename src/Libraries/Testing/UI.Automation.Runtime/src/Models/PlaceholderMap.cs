using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Testing.UI.Automation.Runtime.Models;

// The placeholders of one attempt: names such as <rst> for values that differ in every run, such as a generated key.
// Fill puts the values into a test's declared model and texts; Normalize puts the names back into what the product
// printed, so that two runs compare equal. Thread-safe.
//   - A name is a letter, then letters, digits and '-', given without the angle brackets.
//   - Set names a value, Next gives a generated value the automatic name <kind-n>. A name from Set removes the
//     automatic name of its value (its number is not used again); between two names from Set the first normalizes.
//   - A name set again fills with its later value, and its earlier values still normalize to it.
//   - A value under 4 characters fills but never normalizes, as SecretRedactor leaves short texts alone; nor does a
//     name of the target with the value "default", an ordinary word of the product.
//   - The names of the target (SetTarget) are replaced as whole tokens only: no letter, digit, '_' or '-' next to them.
// warn: where an unknown placeholder of Fill is logged, once per name. location: where the test's model is, such as
// "SchemaRestoreTests.json: Schema_Restore[0] (type)", the start of Fill's problems.
public sealed partial class PlaceholderMap(Action<string>? warn = null, string? location = null)
{
    private const int MinimumLength = 4;
    private const string NeverNormalizedTarget = "default";

    private readonly object gate = new();
    private readonly OrderedDictionary<string, string> values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Owner> owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> numbers = new(StringComparer.Ordinal);
    private readonly HashSet<string> warned = new(StringComparer.Ordinal);
    private Normalizer? normalizer;

    // "<rst>" and its value, in the order of registration; a name set again shows its later value.
    public IReadOnlyDictionary<string, string> Values
    {
        get
        {
            lock (gate)
            {
                var copy = new OrderedDictionary<string, string>(values.Count, StringComparer.Ordinal);
                foreach (var (name, value) in values)
                {
                    copy.Add($"<{name}>", value);
                }

                return copy;
            }
        }
    }

    // Names a value; returns it. forms: other texts of the same value, such as a path with the other separator, which
    // normalize to the same name.
    public string Set(string name, string value, params string[] forms)
    {
        CheckName(name, nameof(name));
        CheckValue(value, nameof(value));
        ArgumentNullException.ThrowIfNull(forms);
        foreach (var form in forms)
        {
            CheckValue(form, nameof(forms));
        }

        lock (gate)
        {
            // A name that was automatic is the test's own from now on.
            foreach (var (text, owner) in owners.Where(pair => pair.Value.Automatic && string.Equals(pair.Value.Name, name, StringComparison.Ordinal)).ToList())
            {
                owners[text] = owner with { Automatic = false };
            }

            foreach (var text in new[] { value }.Concat(forms).Distinct(StringComparer.Ordinal))
            {
                if (!owners.TryGetValue(text, out var owner))
                {
                    owners[text] = new Owner(name, Automatic: false, Target: false);
                }
                else if (owner.Automatic)
                {
                    values.Remove(owner.Name);
                    owners[text] = new Owner(name, Automatic: false, Target: false);
                }
            }

            values[name] = value;
            normalizer = null;
        }

        return value;
    }

    // Gives a generated value the automatic name <kind-n>, n counting from 1 per kind; returns the value. A value that
    // has a name already keeps it, and no number is used.
    public string Next(string kind, string value)
    {
        CheckName(kind, nameof(kind));
        CheckValue(value, nameof(value));

        lock (gate)
        {
            if (owners.ContainsKey(value))
            {
                return value;
            }

            string name;
            do
            {
                numbers[kind] = numbers.GetValueOrDefault(kind) + 1;
                name = $"{kind}-{numbers[kind]}";
            }
            while (values.ContainsKey(name));

            owners[value] = new Owner(name, Automatic: true, Target: false);
            values[name] = value;
            normalizer = null;
        }

        return value;
    }

    // Replaces each <name> with its value. An unknown name stays as it is and is logged once.
    public string Fill(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains('<', StringComparison.Ordinal))
        {
            return text;
        }

        Dictionary<string, string> known;
        lock (gate)
        {
            known = new Dictionary<string, string>(values, StringComparer.Ordinal);
        }

        return PlaceholderPattern().Replace(text, match =>
        {
            var name = match.Groups["name"].Value;
            if (known.TryGetValue(name, out var value))
            {
                return value;
            }

            Warn(name);
            return match.Value;
        });
    }

    // A new instance of the record with every string and every property name filled: the record is serialized by its own
    // type with the options of the JSON models (ScenarioVariant.Bind) and bound again as strictly.
    public T Fill<T>(T record)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record is JsonNode or JsonDocument or JsonElement)
        {
            throw new ArgumentException($"Fill<T> fills records; use FillJson for a {record.GetType().Name}.", nameof(record));
        }

        var type = record.GetType();
        var at = location ?? type.Name;
        return (T)ScenarioVariant.Deserialize(type, at, () =>
        {
            var filled = FillNode(JsonSerializer.SerializeToNode(record, type, ScenarioVariant.BindOptions), at);
            return filled?.Deserialize(type, ScenarioVariant.BindOptions);
        });
    }

    // A filled copy of the document: every string and every property name.
    public JsonNode FillJson(JsonNode document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return FillNode(document, location ?? document.GetType().Name)!;
    }

    // Each registered value becomes its <name>: in one pass, the longest value first, matched ordinally.
    public string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Normalizer? current;
        lock (gate)
        {
            current = normalizer ??= Normalizer.Of(owners);
        }

        return current.Pattern is null ? text : current.Pattern.Replace(text, match => $"<{current.Names[match.Value]}>");
    }

    // Whether the text is a placeholder name: a letter, then letters, digits and '-'.
    internal static bool IsName(string text)
    {
        return NamePattern().IsMatch(text);
    }

    // A name of the target: replaced as a whole token only.
    internal void SetTarget(string name, string value)
    {
        CheckName(name, nameof(name));
        CheckValue(value, nameof(value));

        lock (gate)
        {
            owners.TryAdd(value, new Owner(name, Automatic: false, Target: true));
            values[name] = value;
            normalizer = null;
        }
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"<(?<name>[A-Za-z][A-Za-z0-9-]*)>", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();

    private static void CheckName(string name, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, parameter);
        if (name.StartsWith('<') && name.EndsWith('>'))
        {
            throw new ArgumentException($"Name the placeholder {name} without the angle brackets: \"{name[1..^1]}\".", parameter);
        }

        if (!NamePattern().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is no placeholder name: a letter, then letters, digits and '-'.", parameter);
        }
    }

    private static void CheckValue(string value, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        if (value.Length == 0)
        {
            throw new ArgumentException("A placeholder's value must not be empty.", parameter);
        }
    }

    private JsonNode? FillNode(JsonNode? node, string at)
    {
        return JsonStrings.Map(node, Fill, clash => throw new ScenarioModelException(
            [$"{at}: {clash.Path}: the keys {clash.First} and {clash.Second} are both {clash.Mapped} when filled."]));
    }

    private void Warn(string name)
    {
        bool first;
        lock (gate)
        {
            first = warned.Add(name);
        }

        if (first)
        {
            warn?.Invoke($"{(location is null ? string.Empty : $"{location}: ")}<{name}> is no placeholder of the test, so it stays as it is.");
        }
    }

    private sealed record Owner(string Name, bool Automatic, bool Target);

    // One expression of every value that normalizes, the longest first, and the name of each value.
    private sealed record Normalizer(Regex? Pattern, IReadOnlyDictionary<string, string> Names)
    {
        // A letter, a digit, '_' or '-' next to a name of the target makes it a part of a longer token.
        private const string TokenCharacter = @"[\p{L}\p{N}_-]";

        public static Normalizer Of(IReadOnlyDictionary<string, Owner> owners)
        {
            var normalized = owners
                .Where(pair => pair.Key.Length >= MinimumLength && !(pair.Value.Target && string.Equals(pair.Key, NeverNormalizedTarget, StringComparison.Ordinal)))
                .OrderByDescending(pair => pair.Key.Length)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .ToList();
            if (normalized.Count == 0)
            {
                return new Normalizer(null, new Dictionary<string, string>());
            }

            var alternatives = normalized.Select(pair => pair.Value.Target
                ? $"(?<!{TokenCharacter}){Regex.Escape(pair.Key)}(?!{TokenCharacter})"
                : Regex.Escape(pair.Key));
            return new Normalizer(
                new Regex(string.Join('|', alternatives), RegexOptions.CultureInvariant),
                normalized.ToDictionary(pair => pair.Key, pair => pair.Value.Name, StringComparer.Ordinal));
        }
    }
}
