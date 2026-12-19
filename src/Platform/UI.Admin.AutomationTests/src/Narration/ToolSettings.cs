using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The settings and the case system of the tools around the tests: the narration checks, the case snapshot, the recording
// selection and the freshness check. The settings are the layers of the recording profile (UITESTS_PROFILE names others),
// the user secrets of the test assembly and the test parameters. The case system is the one of Reporting:CaseSystem
// among the providers of PlatformAutomationSetup; unset, it is the one configured system that reads cases: Testiny, whose
// section the recording profile has. The tools compare the case ids of the tests in its CanonicalCaseId.
public static class ToolSettings
{
    public const string DefaultProfile = "recording";

    private static readonly PlatformAutomationSetup Setup = new();

    // The test management providers of the suite, as its runs have them.
    public static IReadOnlyList<ITestManagementProvider> Providers => Setup.TestManagementProviders;

    public static UiAutomationSettings Load()
    {
        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            UserSecretsAssembly = typeof(ToolSettings).Assembly,
            Profile = Environment.GetEnvironmentVariable(UiAutomationSettingsLoader.ProfileVariable) ?? DefaultProfile,
            Parameters = TestParameters.Read(),
        });
    }

    // The case system of the settings; throws UiAutomationSettingsException, which names Reporting:CaseSystem, when there
    // is none or the setting is ambiguous or wrong.
    public static CaseSystem ResolveCaseSystem(UiAutomationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return CaseSystem.Resolve(settings, Setup);
    }

    // The case system of the settings, or null when Reporting:CaseSystem is not set and no system that reads cases is
    // configured; throws UiAutomationSettingsException as CaseSystem.Find does.
    public static CaseSystem? FindCaseSystem(UiAutomationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return CaseSystem.Find(settings, Setup);
    }

    // The provider of a system by its name, e.g. the system that case-steps.json was read from.
    public static ITestManagementProvider Provider(string system)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(system);
        return Providers.FirstOrDefault(provider => string.Equals(provider.System, system.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"No test management provider of the suite has the system '{system}'; registered: {string.Join(", ", Providers.Select(provider => provider.System))}.");
    }
}
