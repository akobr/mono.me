namespace _42.Testing.UI.Automation.Runtime.Settings;

// Recording:Review: with Enabled, each recorded test that passed gets review.json next to its timeline: for each step of
// its case, whether the verifications of the recording back what the step promises. The checks that need no model run
// always; a reviewer (IRecordingReviewerProvider of the setup, configured in Recording:Review:<Name>, e.g.
// Recording:Review:Anthropic with its ApiKey) adds a verdict, the evidence and the gaps per step. Without a reviewer the
// review has the checks only.
public sealed class RecordingReviewSettings
{
    public bool Enabled { get; set; }

    // The reviewer whose section to use when several are configured; the first configured provider when unset.
    public string? Reviewer { get; set; }
}
