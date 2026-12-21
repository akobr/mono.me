using _42.Testing.UI.Automation.Runtime.Access;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A setup that names its target as the Platform's suites do: the organization from its own key of Target, the host of
// the base URL as the project, and a view it has no value for (left out).
internal sealed class NamedSetup : IUiAutomationSetup
{
    public string ReadmeHint => "src/Sample/README.md";

    public IReadOnlyList<ISignInFlow> SignInFlows => [];

    public IReadOnlyList<ITestManagementProvider> TestManagementProviders => [];

    public IReadOnlyList<IRecordingStoreProvider> RecordingStoreProviders => [];

    public IReadOnlyDictionary<string, string> TargetPlaceholders(UiAutomationSettings settings)
    {
        return new Dictionary<string, string>
        {
            ["organization"] = settings.Configuration["Target:Organization"] ?? string.Empty,
            ["project"] = new Uri(settings.Target.BaseUrl!).Host,
            ["view"] = string.Empty,
        };
    }
}
