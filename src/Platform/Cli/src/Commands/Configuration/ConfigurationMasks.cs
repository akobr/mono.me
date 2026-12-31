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
    // @[\@acme] writes it, and a mail address may look like it holds the expression of another value. So is a text that
    // @config copied or an object binding has as it is.
    public static IReadOnlyList<DocumentLeaf> FindUnresolved(IReadOnlyList<DocumentLeaf> resolved, IReadOnlyDictionary<string, string> effective)
    {
        var expressions = effective.Where(value => IsExpression(value.Value)).ToList();
        var objectBindings = FindObjectBindings(effective);

        return resolved
            .Where(value => value.Kind == DocumentValueKind.String && value.Value.Contains('@', StringComparison.Ordinal))
            .Where(IsUnresolved)
            .ToList();

        bool IsUnresolved(DocumentLeaf value)
        {
            foreach (var (path, expression) in expressions)
            {
                if (IsWithin(value.Path, path))
                {
                    var (copied, sure) = FindCopied(expression, effective);
                    return string.Equals(value.Value, expression, StringComparison.Ordinal)
                        || HoldsExpressionOf(value.Value, copied, sure);
                }
            }

            return !effective.ContainsKey(value.Path)
                && objectBindings.Any(binding => IsWithin(value.Path, binding.Path) && IsLeftBy(binding, value.Value));
        }
    }

    // Whether an engine got an expression that may need a secret. What it made of one that the API withheld, such as a part of
    // the expression, cannot be recognized in its result. What a $definition writes stands in the document as it is, for
    // FindUnresolved, unless another engine gets it: the one of the object binding around, or of one that the $definition
    // writes. A field of an annotation or a copied text may hold an expression too. The engine gets it as the text it is, and what
    // the API leaves of it in the result has an @.
    public static bool HasObjectBindingThatMayNeedSecrets(IReadOnlyList<DocumentLeaf> resolved, IReadOnlyDictionary<string, string> effective)
    {
        return FindObjectBindings(effective).Any(binding => binding.Given.Any(expression => MayNeedSecret(expression, effective))
            || (binding.Given.Count > 0 && resolved.Any(value => value.Kind == DocumentValueKind.String && value.Value.Contains('@', StringComparison.Ordinal) && IsWithin(value.Path, binding.Path)))
            || ((binding.Given.Count > 0 || binding.Starts.Count > 0)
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
        return HoldsExpressionOf(value, binding.Texts, binding.SureCopies, binding)
            || binding.Starts.Any(start => value.StartsWith(start, StringComparison.Ordinal));
    }

    // Every object binding of the effective document: its path, the expressions of its $context, these with the texts of the
    // binding and what @config copies in it, those of the copies that are sure, how the expressions that its $definition
    // writes start, and what it writes right behind a value: these texts, or another value.
    private static List<ObjectBinding> FindObjectBindings(IReadOnlyDictionary<string, string> effective)
    {
        return effective
            .Where(value => value.Value is "jsone" or "jlogic" && value.Key.EndsWith(ObjectBindingKind, StringComparison.Ordinal))
            .Select(value => value.Key[..^ObjectBindingKind.Length])
            .Select(path =>
            {
                var stored = effective.Where(value => value.Value.Contains('@', StringComparison.Ordinal) && IsWithin(value.Key, path)).ToLookup(value => IsOfContext(value.Key), value => value.Value);
                var given = stored[true].Where(IsExpression).ToList();
                var definition = effective.Where(value => IsWithin(value.Key, path) && !IsOfContext(value.Key)).ToList();
                var copies = given.Concat(stored[false]).Select(text => FindCopied(text, effective)).ToList();
                return new ObjectBinding(
                    path,
                    given,
                    stored[true].Concat(stored[false].Where(text => !IsExpression(text)))
                        .Concat(copies.SelectMany(copy => copy.Texts))
                        .ToHashSet(StringComparer.Ordinal),
                    copies.SelectMany(copy => copy.Sure).ToHashSet(StringComparer.Ordinal),
                    stored[false].SelectMany(ExpressionStarts).ToList(),
                    definition.SelectMany(value => TextsBehindAValue(value.Key, value.Value)).ToList(),
                    JoinsValues(definition));
            })
            .ToList();
    }

    private static bool IsExpression(string text)
    {
        return text.StartsWith('@');
    }

    // The strings with an @ that the calls of @config in the text can copy, expressions and texts: those at or below the path
    // of each, and what these expressions copy themselves. A path that is computed, a filter, or not in the document, may be
    // any; Sure are the strings that a plain path copies.
    private static (IReadOnlySet<string> Texts, IReadOnlySet<string> Sure) FindCopied(string text, IReadOnlyDictionary<string, string> effective)
    {
        var copied = new HashSet<string>(StringComparer.Ordinal);
        var sure = new HashSet<string>(StringComparer.Ordinal);
        var texts = new Queue<(string Text, bool IsSure)>([(text, true)]);

        while (texts.TryDequeue(out var next))
        {
            foreach (Match call in ConfigCall().Matches(next.Text))
            {
                var path = call.Groups["query"] is { Success: true } query ? FindPath(query.Value, effective) : null;
                var isSure = next.IsSure && path is not null;

                foreach (var (valuePath, value) in effective)
                {
                    if (!value.Contains('@', StringComparison.Ordinal) || (path is not null && !IsWithin(valuePath, path)))
                    {
                        continue;
                    }

                    var isNew = copied.Add(value);

                    if (((isSure && sure.Add(value)) || isNew) && IsExpression(value))
                    {
                        texts.Enqueue((value, isSure));
                    }
                }
            }
        }

        return (copied, sure);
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

    // Not a field of an annotation, nor a copy without an expression in it, which are the same with and without secrets.
    // Anything else may be a pair, whose level the expression does not say.
    private static bool MayNeedSecret(string expression, IReadOnlyDictionary<string, string> effective)
    {
        return !CallWithoutPair().IsMatch(expression) || FindCopied(expression, effective).Texts.Any(IsExpression);
    }

    // @annotation("/tier"), @annotation("/tier", "Subject") or @config("/db/host") alone, without a binding in it.
    [GeneratedRegex("""^@(?:annotation\(\s*"[^"\\]*"\s*(?:,\s*"[^"\\]*"\s*)?|config\(\s*"[^"\\]*"\s*)\)\z""", RegexOptions.CultureInvariant)]
    private static partial Regex CallWithoutPair();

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

    // _db in "${name}_db", in {"$eval": "name + '_db'"} and in {"cat": [{"var": "name"}, "_db"]}. Only a text that a longer
    // name could go on with: what starts with another character ends the name anyway.
    private static IEnumerable<string> TextsBehindAValue(string path, string text)
    {
        var texts = TextBehindAValue().Matches(text).Select(match => match.Groups["text"].Value);
        return text.Length > 0 && IsNameCharacter(text[0]) && ItemOfCat().Match(path) is { Success: true, Groups: var groups } && groups["rest"].Length == 0
            ? texts.Prepend(text)
            : texts;
    }

    // Two values with nothing between them: "${name}${suffix}", {"$eval": "name + suffix"} and
    // {"cat": [{"var": "name"}, {"var": "suffix"}]}.
    private static bool JoinsValues(IReadOnlyList<KeyValuePair<string, string>> definition)
    {
        var items = definition
            .Select(value => (Match: ItemOfCat().Match(value.Key), value.Value))
            .Where(item => item.Match.Success && (item.Match.Groups["rest"].Length > 0 || item.Value.Length == 0))
            .Select(item => (List: item.Match.Groups["list"].Value, Index: int.Parse(item.Match.Groups["index"].ValueSpan, CultureInfo.InvariantCulture)))
            .ToHashSet();

        return items.Any(item => items.Contains((item.List, item.Index + 1)))
            || definition.Any(value => ValueBehindAValue().IsMatch(value.Value));
    }

    [GeneratedRegex("""[}'"](?<text>[\p{L}\p{Nd}_][^'"$]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex TextBehindAValue();

    [GeneratedRegex("""\}\$\{|[\p{L}\p{Nd}_)\]]\s*\+\s*[\p{L}_(\[]""", RegexOptions.CultureInvariant)]
    private static partial Regex ValueBehindAValue();

    [GeneratedRegex("""\A(?<list>.*\.cat)\[(?<index>[0-9]{1,9})\](?<rest>.*)\z""", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ItemOfCat();

    private static bool IsWithin(string path, string parent)
    {
        return path.StartsWith(parent, StringComparison.Ordinal)
            && (path.Length == parent.Length || path[parent.Length] is '.' or '[');
    }

    // One of the expressions, unless the value is one of the texts next to them. Behind a sure copy may be any text, a letter
    // too: @[@config("/name")_db]. Another expression that a letter follows may be a part of a text that only looks like it.
    // binding: the object binding that made the value.
    private static bool HoldsExpressionOf(string value, IReadOnlySet<string> strings, IReadOnlySet<string> sureCopies, ObjectBinding? binding = null)
    {
        return (IsExpression(value) || !strings.Contains(value))
            && strings.Any(text => IsExpression(text) && HoldsExpression(value, text, isWholeName: !sureCopies.Contains(text), binding));
    }

    // The expression as it is or as a part of JSON (a section in a longer text, $json), also in the case that uppercase() and
    // lowercase() give it. What an engine made of a part of it looks like any text.
    private static bool HoldsExpression(string value, string expression, bool isWholeName, ObjectBinding? binding)
    {
        return new[] { expression, JsonConvert.ToString(expression)[1..^1] }
            .SelectMany(text => new[] { text, text.ToUpperInvariant(), text.ToLowerInvariant() })
            .Any(text => HoldsText(value, text, isWholeName, binding));
    }

    // isWholeName: not the start of a longer name, as @db.pass is no part of @db.password, unless an object binding made that
    // name. It did when its $definition writes what follows, and may have when it puts values together, or when the value starts
    // with @db.pass: the API evaluates such a result, and leaves it only when nothing has that name. For the last two, a single
    // word does not count, as @acmecorp may be a text that a pair holds.
    private static bool HoldsText(string value, string text, bool isWholeName, ObjectBinding? binding)
    {
        if (!isWholeName)
        {
            return value.Contains(text, StringComparison.Ordinal);
        }

        for (var index = value.IndexOf(text, StringComparison.Ordinal); index >= 0; index = value.IndexOf(text, index + 1, StringComparison.Ordinal))
        {
            var end = index + text.Length;

            if (end == value.Length || !IsNameCharacter(text[^1]) || !IsNameCharacter(value[end]))
            {
                return true;
            }

            if (binding is not null
                && (((index == 0 || binding.JoinsValues) && !text.Skip(1).All(IsNameCharacter))
                    || binding.Endings.Any(ending => value.AsSpan(end).StartsWith(ending, StringComparison.OrdinalIgnoreCase))))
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

    private sealed record ObjectBinding(string Path, IReadOnlyList<string> Given, IReadOnlySet<string> Texts, IReadOnlySet<string> SureCopies, IReadOnlyList<string> Starts, IReadOnlyList<string> Endings, bool JoinsValues);
}
