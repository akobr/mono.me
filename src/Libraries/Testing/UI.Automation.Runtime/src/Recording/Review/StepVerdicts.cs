namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// The verdicts of a case step in review.json; a reviewer gives the first four, the checks the rest.
public static class StepVerdicts
{
    public const string Covered = "covered";
    public const string Partial = "partial";
    public const string Uncovered = "uncovered";
    public const string NotNarrated = "not-narrated";
    public const string NoExpectation = "no-expectation";
    public const string Unreviewed = "unreviewed";

    public static string Of(StepVerdict verdict)
    {
        return verdict switch
        {
            StepVerdict.Covered => Covered,
            StepVerdict.Partial => Partial,
            StepVerdict.Uncovered => Uncovered,
            StepVerdict.NoExpectation => NoExpectation,
            _ => Unreviewed,
        };
    }

    // A verdict that names something the case promises and the recording does not show.
    public static bool IsGap(string verdict)
    {
        return verdict is Partial or Uncovered or NotNarrated;
    }
}
