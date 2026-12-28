using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using _42.Platform.Storyteller.ConfigurationFormats;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Cli.Commands.Configuration;

// The values of a resolved configuration to mask in the log of a GitHub Actions job, and its unresolved bindings, from
// the values of the resolved and the effective document by JSON path. The read has no secret paths, so under Bound a
// value is possibly secret when resolution produced it: its path has no value in the effective document, or another
// one. That over-masks bound public values and cannot see a secret stored literally, which is what All is for.
internal static partial class ConfigurationMasks
{
    // Masking 1 or on would hide those characters in the whole log.
    public const int MinimumBoundLength = 4;

    // The parts of an object binding, as their paths end.
    private const string ObjectBindingKind = "['$binding']";
    private const string ObjectBindingContext = "['$context']";
    private const string ObjectBindingDefinition = "['$definition']";

    // An object binding that a $definition writes, as $$binding (or with more $).
    private const string WrittenObjectBindingKind = "$$binding']";

    // Every value of the document, without the rules of the formats: an effective document with object bindings may
    // break them.
    public static IReadOnlyList<DocumentLeaf> ReadValues(JToken? content)
    {
        return DocumentFlattener.Read(ConfigurationFormatter.Canonicalize(content), validate: false);
    }

    public static IReadOnlyDictionary<string, string> ByPath(IReadOnlyList<DocumentLeaf> values)
    {
        var byPath = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var value in values)
        {
            byPath.TryAdd(value.Path, value.Value);
        }

        return byPath;
    }

    // The strings with a binding nobody evaluated: its pair does not exist, the caller lacks Secrets.Read, or the API
    // withheld the secrets. Such a string is the expression that the effective document has at its path. It also holds an
    // expression that @config copied, as @config reads the document before any binding is evaluated, for the string itself,
    // for a section above it, or into a longer text. Any other string with an @ is a value: a pair may hold @acme,
    // @[\@acme] writes it, and a mail address may look like it holds the expression of another value. So is a text that the
    // document has as it is, also when @config copied it.
    public static IReadOnlyList<DocumentLeaf> FindUnresolved(IReadOnlyList<DocumentLeaf> resolved, IReadOnlyDictionary<string, string> effective)
    {
        var expressions = effective.Where(value => IsExpression(value.Value)).ToList();
        var texts = effective.Values.Where(value => !IsExpression(value)).ToHashSet(StringComparer.Ordinal);
        var objectBindings = FindObjectBindings(effective);

        return resolved
            .Where(value => value.Kind == DocumentValueKind.String && value.Value.Contains('@', StringComparison.Ordinal) && !texts.Contains(value.Value))
            .Where(IsUnresolved)
            .ToList();

        bool IsUnresolved(DocumentLeaf value)
        {
            foreach (var (path, expression) in expressions)
            {
                if (IsWithin(value.Path, path))
                {
                    return string.Equals(value.Value, expression, StringComparison.Ordinal)
                        || FindCopied(expression, effective).Any(copied => HoldsExpression(value.Value, copied));
                }
            }

            return !effective.ContainsKey(value.Path)
                && objectBindings.Any(binding => IsWithin(value.Path, binding.Path) && IsLeftBy(binding, value.Value));
        }
    }

    // Whether an engine got an expression. What it made of a secret that the API withheld, such as a part of the expression,
    // cannot be recognized in its result. What a $definition writes stands in the document as it is, for FindUnresolved,
    // unless another engine gets it: the one of the object binding around, or of one that the $definition writes.
    public static bool HasObjectBindingWithExpression(IReadOnlyDictionary<string, string> effective)
    {
        return FindObjectBindings(effective).Any(binding => binding.Given.Count > 0
            || (binding.Starts.Count > 0
                && (IsOfContext(binding.Path) || effective.Keys.Any(path => IsWithin(path, binding.Path) && path.EndsWith(WrittenObjectBindingKind, StringComparison.Ordinal)))));
    }

    // effective: null when it is unknown, and every string and number counts as produced by resolution. written: the
    // format of the --export file of the same run, whose escaped values are masked too.
    public static MaskPlan Plan(IReadOnlyList<DocumentLeaf> resolved, IReadOnlyDictionary<string, string>? effective, MaskMode mode, ConfigurationFormat? written = null)
    {
        var masked = new List<DocumentLeaf>();
        var tooShort = new List<DocumentLeaf>();

        foreach (var value in resolved)
        {
            // The runner refuses to mask a blank value.
            if (value.Kind == DocumentValueKind.Boolean || string.IsNullOrWhiteSpace(value.Value))
            {
                continue;
            }

            if (mode == MaskMode.All)
            {
                masked.Add(value);
                continue;
            }

            var isBound = effective is null
                || !effective.TryGetValue(value.Path, out var effectiveValue)
                || !string.Equals(effectiveValue, value.Value, StringComparison.Ordinal);

            if (!isBound)
            {
                continue;
            }

            if (value.Value.Length < MinimumBoundLength)
            {
                tooShort.Add(value);
                continue;
            }

            masked.Add(value);
        }

        return new MaskPlan(masked, tooShort, MaskData(masked, written));
    }

    // The result of an object binding has paths of its own. The engine got the expressions of its $context as text, also to
    // put into a longer one, and the API evaluates the bindings that its $definition writes.
    private static bool IsLeftBy(ObjectBinding binding, string value)
    {
        return binding.Given.Concat(binding.Copied).Any(expression => HoldsExpression(value, expression))
            || binding.Starts.Any(start => value.StartsWith(start, StringComparison.Ordinal));
    }

    // Every object binding of the effective document: its path, the expressions of its $context, those that @config copies
    // in it, and how those that its $definition writes start.
    private static List<ObjectBinding> FindObjectBindings(IReadOnlyDictionary<string, string> effective)
    {
        return effective
            .Where(value => value.Value is "jsone" or "jlogic" && value.Key.EndsWith(ObjectBindingKind, StringComparison.Ordinal))
            .Select(value => value.Key[..^ObjectBindingKind.Length])
            .Select(path =>
            {
                var stored = effective.Where(value => value.Value.Contains('@', StringComparison.Ordinal) && IsWithin(value.Key, path)).ToLookup(value => IsOfContext(value.Key), value => value.Value);
                var given = stored[true].Where(IsExpression).ToList();
                return new ObjectBinding(
                    path,
                    given,
                    given.Concat(stored[false]).SelectMany(text => FindCopied(text, effective)).Distinct(StringComparer.Ordinal).ToList(),
                    stored[false].SelectMany(ExpressionStarts).ToList());
            })
            .ToList();
    }

    private static bool IsExpression(string text)
    {
        return text.StartsWith('@');
    }

    // The expressions that the calls of @config in the text can copy: those at or below the path of each, and what these
    // copy themselves. A path that is computed, or not in the document, may be any.
    private static HashSet<string> FindCopied(string text, IReadOnlyDictionary<string, string> effective)
    {
        var copied = new HashSet<string>(StringComparer.Ordinal);
        var texts = new Queue<string>([text]);

        while (texts.TryDequeue(out var next))
        {
            foreach (Match call in ConfigCall().Matches(next))
            {
                var path = call.Groups["query"] is { Success: true } query ? FindPath(query.Value, effective) : null;

                foreach (var (valuePath, value) in effective)
                {
                    if (IsExpression(value) && (path is null || IsWithin(valuePath, path)) && copied.Add(value))
                    {
                        texts.Enqueue(value);
                    }
                }
            }
        }

        return copied;
    }

    // The path of a JSON Pointer or a plain JSONPath as the values have it; null when the document has none there.
    private static string? FindPath(string query, IReadOnlyDictionary<string, string> effective)
    {
        var path = JsonPaths.Root;

        if (query.StartsWith('$'))
        {
            try
            {
                path = JsonPaths.Of(JsonPaths.Parse(query));
            }
            catch (JsonPathFormatException)
            {
                return null;
            }

            return IsInDocument(path) ? path : null;
        }

        foreach (var segment in query.Split('/').Skip(1).Select(segment => segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)))
        {
            var property = JsonPaths.Property(path, segment);

            if (IsInDocument(property))
            {
                path = property;
            }
            else if (int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && IsInDocument(JsonPaths.Item(path, index)))
            {
                path = JsonPaths.Item(path, index);
            }
            else
            {
                return null;
            }
        }

        return path;

        bool IsInDocument(string candidate)
        {
            return effective.Keys.Any(valuePath => IsWithin(valuePath, candidate));
        }
    }

    // @config("/db/password"), and without the group any other call.
    [GeneratedRegex("""@config\s*\((?:\s*"(?<query>[^"\\]*)"\s*\))?""", RegexOptions.CultureInvariant)]
    private static partial Regex ConfigCall();

    // One object binding may stand in the $context or the $definition of another; the nearest of them counts.
    private static bool IsOfContext(string path)
    {
        return path.LastIndexOf(ObjectBindingContext, StringComparison.Ordinal) > path.LastIndexOf(ObjectBindingDefinition, StringComparison.Ordinal);
    }

    // An expression that a program writes starts a text of it, or a text in quotes, and is known up to the next quote or
    // the part that the engine fills in: @db. in "@db.${name}" and in {"$eval": "'@db.' + name"}.
    private static IEnumerable<string> ExpressionStarts(string text)
    {
        for (var index = text.IndexOf('@', StringComparison.Ordinal); index >= 0; index = text.IndexOf('@', index + 1))
        {
            if (index > 0 && text[index - 1] is not ('\'' or '"'))
            {
                continue;
            }

            var length = text.AsSpan(index).IndexOfAny('\'', '"', '$');
            yield return length < 0 ? text[index..] : text.Substring(index, length);
        }
    }

    private static bool IsWithin(string path, string parent)
    {
        return path.StartsWith(parent, StringComparison.Ordinal)
            && (path.Length == parent.Length || path[parent.Length] is '.' or '[');
    }

    // The expression as it is, as a part of JSON (a section in a longer text, $json), or in the case that uppercase() and
    // lowercase() give it. What an engine made of a part of it looks like any text.
    private static bool HoldsExpression(string value, string expression)
    {
        return HoldsText(value, expression)
            || HoldsText(value, JsonConvert.ToString(expression)[1..^1])
            || HoldsText(value, expression.ToUpperInvariant())
            || HoldsText(value, expression.ToLowerInvariant());
    }

    // Not the start of a longer name: @db.pass is no part of @db.password.
    private static bool HoldsText(string value, string text)
    {
        for (var index = value.IndexOf(text, StringComparison.Ordinal); index >= 0; index = value.IndexOf(text, index + 1, StringComparison.Ordinal))
        {
            var end = index + text.Length;

            if (end == value.Length || !IsNameCharacter(text[^1]) || !IsNameCharacter(value[end]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNameCharacter(char character)
    {
        return char.IsLetterOrDigit(character) || character == '_';
    }

    // Each distinct value, and every line of a multi-line value, as the runner masks a single line of it otherwise. The
    // lines are masked whatever their length: a short one is still a part of a secret. With a file in properties, env or
    // yaml, also the value as that file writes it, where the runner would not find it.
    private static IReadOnlyList<string> MaskData(IEnumerable<DocumentLeaf> masked, ConfigurationFormat? written)
    {
        var data = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var value in masked)
        {
            if (seen.Add(value.Value))
            {
                data.Add(value.Value);
            }

            if (written is { } format && WrittenValue(value.Value, format) is { } writtenValue && seen.Add(writtenValue))
            {
                data.Add(writtenValue);
            }

            if (value.Value.AsSpan().IndexOfAny('\r', '\n') < 0)
            {
                continue;
            }

            foreach (var line in value.Value.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
            {
                if (!string.IsNullOrWhiteSpace(line) && seen.Add(line))
                {
                    data.Add(line);
                }
            }
        }

        return data;
    }

    // The runner hides a masked value also in a few encodings of it, its JSON escape among them, which is how flat and
    // the JSON content write it. properties writes every character outside printable ASCII as \uXXXX (U+00E4 as
    // \u00E4), yaml its control characters with upper-case hex, and env keeps them raw between double quotes, which
    // escape a backslash. Null when the file writes the value or its JSON escape.
    private static string? WrittenValue(string value, ConfigurationFormat format)
    {
        if (format is not (ConfigurationFormat.Properties or ConfigurationFormat.Env or ConfigurationFormat.Yaml))
        {
            return null;
        }

        // "v=" and the value in properties, "V=" in env, "v: " in yaml, and a line end.
        var line = ConfigurationFormatter.Format(new JObject { ["v"] = value }, format).Text;
        var text = line[(format == ConfigurationFormat.Yaml ? 3 : 2)..^1];

        if (text.Length >= 2 && text[0] is '"' or '\'' && text[^1] == text[0])
        {
            text = text[1..^1];
        }

        return text == value || text == JsonConvert.ToString(value)[1..^1] ? null : text;
    }

    private sealed record ObjectBinding(string Path, IReadOnlyList<string> Given, IReadOnlyList<string> Copied, IReadOnlyList<string> Starts);
}
