namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// The verdicts of a case in review.json: covered (every step backed, or promising nothing), gaps (a step partial,
// uncovered or not narrated), unreviewed (otherwise).
public static class CaseVerdicts
{
    public const string Covered = "covered";
    public const string Gaps = "gaps";
    public const string Unreviewed = "unreviewed";
}
