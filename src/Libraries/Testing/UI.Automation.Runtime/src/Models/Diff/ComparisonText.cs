using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The texts of one recording made comparable (comparison-text.js of the recording player): the names of the target, the
// target's address, the generated names, the run id, then the patterns of what changes in every run. The names of the
// target count only when both recordings know them (named).
internal sealed class ComparisonText
{
    private const int MinTargetName = 4;

    // .NET also takes the Kelvin sign for a k here, which JavaScript does not; no generated name has one next to it.
    private static readonly IReadOnlyList<(Regex Pattern, string Replacement)> Names = Compile(ComparisonRules.Shared.Names, RegexOptions.IgnoreCase);
    private static readonly IReadOnlyList<(Regex Pattern, string Replacement)> Patterns = Compile(ComparisonRules.Shared.Patterns, RegexOptions.None);

    private readonly TextMap target;
    private readonly string? address;

    // The id of the run in the three forms in which a test may write it.
    private readonly IReadOnlyList<string> runIds;

    // The timeline's facts of the run win over the input model's, which are the same run's.
    public ComparisonText(InputModelFile? input, string? runId, string? address, bool named)
    {
        target = new TextMap(named ? TargetValues(input) : []);
        var underscored = (runId ?? input?.Run.RunId)?.Replace('-', '_');
        runIds = string.IsNullOrEmpty(underscored) ? [] : [(runId ?? input?.Run.RunId)!, underscored, underscored.ToUpperInvariant()];
        this.address = address ?? input?.Run.Target;
    }

    // The placeholders of the target's own names, such as <organization> and <project>.
    public static IReadOnlySet<string> TargetNamesOf(InputModelFile? input)
    {
        return NamesOfTarget(input).ToHashSet(StringComparer.Ordinal);
    }

    // The normalised text; names, when given, takes the generated names that were replaced, in their order.
    public string Normalize(string text, List<string>? names = null)
    {
        var result = target.Replace(text, wholeWords: true);
        if (!string.IsNullOrEmpty(address))
        {
            result = result.Replace(address, "<base-url>", StringComparison.Ordinal);
        }

        foreach (var (pattern, replacement) in Names)
        {
            result = pattern.Replace(result, match =>
            {
                names?.Add(match.Value);

                // The kind of a name is in lower case whatever the text: AT-…-RST-… is <rst>.
                return match.Result(replacement).ToLowerInvariant();
            });
        }

        foreach (var id in runIds)
        {
            result = result.Replace(id, "<run>", StringComparison.Ordinal);
        }

        foreach (var (pattern, replacement) in Patterns)
        {
            result = pattern.Replace(result, replacement);
        }

        return result;
    }

    private static List<(Regex Pattern, string Replacement)> Compile(IEnumerable<ComparisonRules.TextRule> rules, RegexOptions options)
    {
        return [.. rules.Select(rule => (new Regex(rule.Pattern, options | RegexOptions.CultureInvariant), rule.Replacement))];
    }

    private static IEnumerable<string> NamesOfTarget(InputModelFile? input)
    {
        return input?.Run.Names.Keys.Select(name => $"<{name}>") ?? [];
    }

    // The values of the target's names with their placeholders, in the order of the run's names. A value of less than 4
    // letters and "default" stay, because they are words too.
    private static IEnumerable<KeyValuePair<string, string>> TargetValues(InputModelFile? input)
    {
        foreach (var name in NamesOfTarget(input))
        {
            if (input!.Placeholders.GetValueOrDefault(name) is { Length: >= MinTargetName } value && value != "default")
            {
                yield return new KeyValuePair<string, string>(value, name);
            }
        }
    }
}
