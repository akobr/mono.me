namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of AiAppTests.AiApps_TypedCode_IsCheckedAndCanBeRefused in AiAppTests.json, the codes the test types one after
// another: one of letters, as a device shows it; one with too few digits; one of nine digits that nobody waits for; and the
// code of the mock's request with its digits grouped otherwise than the app shows them.
public sealed record TypedCodesModel(string Letters, string TooShort, string Unknown, string Regrouped)
{
    public string Regrouped { get; } = ModelValue.Require(
        Regrouped,
        !Regrouped.Contains('-', StringComparison.Ordinal),
        "must have no hyphens: the app shows the code with them, so only another grouping tests that the page reads any");
}
