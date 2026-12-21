namespace _42.Testing.UI.Automation.Runtime.Planning;

// One difference between two plans (RunPlan.Compare). TestId: null for a change of the run itself. Part, Before and
// After: only for Changed, the part's name and its two texts. ToString is one stable line: "+ <id>", "- <id>",
// "~ <id>: <part> <before> -> <after>", or "~ run: …" for the run; an empty text is "none", and a line break a space.
public sealed record PlanChange(PlanChangeKind Kind, string? TestId, string? Part = null, string? Before = null, string? After = null)
{
    public const string None = "none";

    public override string ToString()
    {
        return Kind switch
        {
            PlanChangeKind.Added => $"+ {Line(TestId)}",
            PlanChangeKind.Removed => $"- {Line(TestId)}",
            _ => $"~ {(TestId is null ? "run" : Line(TestId))}: {Line(Part)} {Line(Before)} -> {Line(After)}",
        };
    }

    // The text of a value in a change: "none" when empty, one line.
    internal static string Line(string? value)
    {
        return string.IsNullOrEmpty(value) ? None : value.ReplaceLineEndings(" ");
    }
}
