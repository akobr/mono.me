using _42.Platform.UI.Admin.Automation.Pages;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of two tests in AiAppTests.json, AiAppTests.AiApps_LinkOfAnApp_AllowedForTheChosenTime and
// AiAppTests.AiApps_StaleSignIn_IsConfirmedFirst: how long the app may write, one of the durations of the page by its label
// (AiAppsPage.Durations).
public sealed record ConsentDurationModel(string Duration)
{
    public string Duration { get; } = ModelValue.Require(
        Duration,
        Duration != AiAppsPage.DefaultDuration,
        $"must not be {AiAppsPage.DefaultDuration}, which the page has chosen already");
}
