using System;
using System.Collections.Generic;
using System.Linq;
using _42.Platform.Storyteller.ConfigurationFormats;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Cli.Commands.Configuration;

// The values of a resolved configuration to mask in the log of a GitHub Actions job, and its unresolved bindings, from
// the values of the resolved and the effective document by JSON path. The read has no secret paths, so under Bound a
// value is possibly secret when resolution produced it: its path has no value in the effective document, or another
// one. That over-masks bound public values and cannot see a secret stored literally, which is what All is for.
internal static class ConfigurationMasks
{
    // Masking 1 or on would hide those characters in the whole log.
    public const int MinimumBoundLength = 4;

    // The parts of an object binding, as their paths end.
    private const string ObjectBindingKind = "['$binding']";
    private const string ObjectBindingContext = "['$context']";
    private const string ObjectBindingDefinition = "['$definition']";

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
    // withheld the secrets. Such a string is an expression of the effective document: its own, or the one that @config
    // copied, as it reads the document before any binding is evaluated; @config also puts it into a longer text. The
    // result of an object binding has paths of its own. The engine got the expressions of its $context as text, to put
    // into a longer one or to change, and the API evaluates the bindings that its $definition writes. Any other string with
    // an @ is a value: a pair may hold @acme, and @[\@acme] writes it.
    public static IReadOnlyList<DocumentLeaf> FindUnresolved(IReadOnlyList<DocumentLeaf> resolved, IReadOnlyDictionary<string, string> effective)
    {
        var stored = effective.Values.ToHashSet(StringComparer.Ordinal);
        var expressions = stored.Where(IsExpression).ToList();
        var objectBindings = FindObjectBindings(effective);

        return resolved
            .Where(value => value.Kind == DocumentValueKind.String && value.Value.Contains('@', StringComparison.Ordinal))
            .Where(value => stored.Contains(value.Value) ? IsExpression(value.Value) : IsMadeWithExpression(value))
            .ToList();

        bool IsMadeWithExpression(DocumentLeaf value)
        {
            return effective.TryGetValue(value.Path, out var effectiveValue)
                ? CopiesValues(effectiveValue) && expressions.Any(expression => HoldsExpression(value.Value, expression))
                : objectBindings.Any(binding => IsWithin(value.Path, binding.Path)
                    && (binding.Expressions.Any(expression => HoldsExpression(value.Value, expression) || IsPartOf(value.Value, expression))
                        || binding.Starts.Any(start => value.Value.StartsWith(start, StringComparison.Ordinal))));
        }
    }

    // Whether an engine got an expression. What it made of a secret that the API withheld, such as a part of the expression,
    // cannot always be recognized in its result. What a $definition writes stands in the document as it is, for
    // FindUnresolved, unless another engine gets it.
    public static bool HasObjectBindingWithExpression(IReadOnlyDictionary<string, string> effective)
    {
        return FindObjectBindings(effective)
            .Any(binding => binding.Expressions.Count > 0 || (binding.Starts.Count > 0 && IsOfContext(binding.Path)));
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

    // Every object binding of the effective document: its path, the expressions that its engine may have got from its
    // $context, and how those that its $definition writes start.
    private static List<ObjectBinding> FindObjectBindings(IReadOnlyDictionary<string, string> effective)
    {
        return effective
            .Where(value => value.Value is "jsone" or "jlogic" && value.Key.EndsWith(ObjectBindingKind, StringComparison.Ordinal))
            .Select(value => value.Key[..^ObjectBindingKind.Length])
            .Select(path =>
            {
                var stored = effective.Where(value => value.Value.Contains('@', StringComparison.Ordinal) && IsWithin(value.Key, path)).ToLookup(value => IsOfContext(value.Key), value => value.Value);
                var given = stored[true].Where(IsExpression).ToList();
                return new ObjectBinding(path, given.Any(CopiesValues) ? effective.Values.Where(IsExpression).ToList() : given, stored[false].SelectMany(ExpressionStarts).ToList());
            })
            .ToList();
    }

    private static bool IsExpression(string text)
    {
        return text.StartsWith('@');
    }

    // @config("/db/password") reads another value of the document as it is stored, an expression too.
    private static bool CopiesValues(string expression)
    {
        return IsExpression(expression) && expression.Contains("config", StringComparison.Ordinal);
    }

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

    // Not the start of a longer name: @db.pass is no part of @db.password.
    private static bool HoldsExpression(string value, string expression)
    {
        for (var index = value.IndexOf(expression, StringComparison.Ordinal); index >= 0; index = value.IndexOf(expression, index + 1, StringComparison.Ordinal))
        {
            var end = index + expression.Length;

            if (end == value.Length || !IsNameCharacter(expression[^1]) || !IsNameCharacter(value[end]))
            {
                return true;
            }
        }

        return false;
    }

    // The start of the expression, or all of it in another case, as split(password, '.')[0] and uppercase(password) make of
    // it. What an engine made of its other parts looks like any text.
    private static bool IsPartOf(string value, string expression)
    {
        return IsExpression(value)
            && (expression.StartsWith(value, StringComparison.OrdinalIgnoreCase) || value.Contains(expression, StringComparison.OrdinalIgnoreCase));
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

    private sealed record ObjectBinding(string Path, IReadOnlyList<string> Expressions, IReadOnlyList<string> Starts);
}
