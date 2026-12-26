using System.Text.Json;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The constants and patterns of comparing two recordings of a case, src/Libraries/Testing/conformance/rules.json, which
// the assembly embeds: the recording player follows the same file (comparison-rules.js), so the table of a pull request
// and the page it links to say the same. The rules for a changed event and for what is random in it (events, soft) are
// the player's alone.
internal sealed record ComparisonRules(
    ComparisonRules.StepRules Steps,
    ComparisonRules.BlockRules Blocks,
    IReadOnlyList<string> ToastRegions,
    IReadOnlyList<ComparisonRules.TextRule> Names,
    IReadOnlyList<ComparisonRules.TextRule> Patterns)
{
    // The fixed logical name of the embedded file.
    internal const string ResourceName = "_42.Testing.UI.Automation.Runtime.Models.Diff.rules.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static ComparisonRules Shared { get; } = JsonSerializer.Deserialize<ComparisonRules>(ReadText(), Options)!;

    // The embedded file as it is.
    internal static string ReadText()
    {
        using var stream = typeof(ComparisonRules).Assembly.GetManifestResourceStream(ResourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Threshold: the least likeness of a pair; SameNumberBonus: what an equal number of the case adds to it;
    // MovedThreshold: the least likeness of two steps at different places.
    internal sealed record StepRules(StepWeights Weights, double Threshold, double SameNumberBonus, double MovedThreshold);

    internal sealed record StepWeights(double Title, double Expected, double Events);

    // Threshold: the least likeness of two blocks that are nearly the same, ChangeThreshold: that of the words they
    // replace; Context: the lines shown around a block.
    internal sealed record BlockRules(double Threshold, double ChangeThreshold, int Context);

    internal sealed record TextRule(string Pattern, string Replacement);
}
