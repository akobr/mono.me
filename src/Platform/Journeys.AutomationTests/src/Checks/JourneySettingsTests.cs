using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Journeys.AutomationTests.Checks;

// The checks of the journeys' settings (JourneyAutomationSetup.Validate) and their limit (JourneyLimit.Of), over the
// suite's own testsettings.json (and testsettings.dev.json for the dev profile) and the variables of each test: the files
// alone in a file system in memory, the variables a dictionary of UITESTS_* entries, and no user secrets, so a test reads
// no variable and no secret of the machine. Plain TUnit tests, no target.
[Category(JourneyCategories.Checks)]
[Unreported]
public sealed class JourneySettingsTests
{
    private const string ApiMessage = "is not the address of the Storyteller API: an absolute https URL, or http on localhost or a loopback address such as 127.0.0.1, with /api and without user info, a query or a fragment, e.g. http://127.0.0.1:7071/api.";

    // The dev profile as committed: its two addresses come from testsettings.dev.json, not from the test.
    [Test]
    public async Task TheCommittedSettings_WithTheDevProfile_HaveNoError()
    {
        var settings = Load(new Dictionary<string, string?>(), "dev");

        await Assert.That(settings.IsConfigured).IsTrue();
        await Assert.That(ErrorsOf(settings)).IsEmpty();
    }

    // The cases of sform's rule (MachineSignInSettingsTests of the CLI): the address of a machine's STORYTELLER_ENDPOINT.
    [Test]
    [Arguments("")]
    [Arguments("api")]
    [Arguments("http://api.example.com/api")]
    [Arguments("ftp://127.0.0.1/api")]
    [Arguments("http://loopback:7071/api")]
    [Arguments("https://api.example.com/api?code=1")]
    [Arguments("https://api.example.com/api#top")]
    [Arguments("http://127.0.0.1:7071/api?x=1")]
    public async Task AnApiBaseUrl_ThatSformRefuses_IsAnError(string api)
    {
        await Assert.That(ErrorsOf(("Target__ApiBaseUrl", api))).IsEquivalentTo(new[] { $"Target:ApiBaseUrl '{api}' {ApiMessage}" });
    }

    // User info is refused, and its message shows it as ***: it can hold a password.
    [Test]
    public async Task AnApiBaseUrl_WithUserInfo_IsAnError_ThatHidesIt()
    {
        await Assert.That(ErrorsOf(("Target__ApiBaseUrl", "https://user:p4ssw0rd@api.example.com/api"))).IsEquivalentTo(new[]
        {
            $"Target:ApiBaseUrl 'https://***@api.example.com/api' {ApiMessage}",
        });
    }

    [Test]
    [Arguments("https://api.example.com/api")]
    [Arguments("http://localhost:7071/api")]
    [Arguments("http://LOCALHOST:7071/api")]
    [Arguments("http://127.0.0.1:7071/api")]
    [Arguments("http://[::1]:7071/api")]
    public async Task AnApiBaseUrl_ThatSformTakes_IsNoError(string api)
    {
        await Assert.That(ErrorsOf(("Target__ApiBaseUrl", api))).IsEmpty();
    }

    [Test]
    [Arguments("Target__MockScenario", "default")]
    [Arguments("Target__SignIn", "None")]
    public async Task TheMockOfTheAdminUi_IsAnError(string key, string value)
    {
        await Assert.That(ErrorsOf((key, value))).IsEquivalentTo(new[]
        {
            "The journeys need a real API: the mock of the admin UI has its API inside the browser, where sform cannot reach it. Remove Target:MockScenario and set Target:SignIn to AuthKit.",
        });
    }

    // The keys of the admin UI are checked as the admin suite checks them (PlatformTarget.ValidateAdminUi).
    [Test]
    [Arguments("Target__EmailDomain", "ui-tests@example.com", "Target:EmailDomain must be a domain such as example.com.")]
    [Arguments("Target__ApiTimeoutMs", "0", "Target:ApiTimeoutMs 0 is not positive; it is how long a wait for the API may take, e.g. 65000 (two reads at the admin UI's 30 s read timeout).")]
    [Arguments("Target__Organization", "UI_Tests", "Target:Organization 'UI_Tests' is not a Platform name: 2 to 63 lower-case letters, digits and hyphens, not starting with a hyphen.")]
    public async Task AKeyOfTheAdminUi_IsCheckedAsTheAdminSuiteChecksIt(string key, string value, string message)
    {
        await Assert.That(ErrorsOf((key, value))).IsEquivalentTo(new[] { message });
    }

    [Test]
    public async Task AnEmptyPool_IsAnError()
    {
        var settings = Load(Variables());
        settings.Users.Pool = [];

        await Assert.That(ErrorsOf(settings)).IsEquivalentTo(new[]
        {
            "Users:Pool is empty; add the pre-provisioned users to testsettings.local.json and their passwords to the user secrets (docs/Platform/Journeys.AutomationTests/automation-tests.md, \"Configure\").",
        });
    }

    [Test]
    [Arguments("0")]
    [Arguments("-1")]
    public async Task AMaxParallelBelowOne_IsAnError(string value)
    {
        await Assert.That(ErrorsOf(("Journeys__MaxParallel", value))).IsEquivalentTo(new[]
        {
            $"Journeys:MaxParallel {value} is not positive; it is how many journeys run at once, e.g. 1.",
        });
    }

    [Test]
    public async Task ACliTimeoutBelowASecond_IsAnError()
    {
        await Assert.That(ErrorsOf(("Cli__TimeoutMs", "999"))).IsEquivalentTo(new[]
        {
            "Cli:TimeoutMs 999 is less than 1000; it is how long one run of sform may take, e.g. 120000.",
        });
    }

    [Test]
    public async Task ACliPath_ThatDoesNotExist_IsAnError()
    {
        var errors = ErrorsOf(("Cli__Path", "no-sform-here.dll"));

        await Assert.That(errors).HasSingleItem();
        await Assert.That(errors[0]).StartsWith("Cli:Path '").And.Contains("no-sform-here.dll' does not exist;");
    }

    [Test]
    public async Task TheLimit_IsOne_ByDefault()
    {
        await Assert.That(JourneyLimit.Of(Load(Variables()))).IsEqualTo(1);
    }

    [Test]
    [Arguments("3", 3)]
    [Arguments("0", 1)]
    public async Task TheLimit_IsTheSetting_AndAtLeastOne(string value, int limit)
    {
        await Assert.That(JourneyLimit.Of(Load(Variables(("Journeys__MaxParallel", value))))).IsEqualTo(limit);
    }

    // BrowserStack:MaxParallelSessions is a second limit on BrowserStack, and no limit elsewhere.
    [Test]
    [Arguments("BrowserStack", "3", "2", 2)]
    [Arguments("BrowserStack", "1", "5", 1)]
    [Arguments("BrowserStack", "4", "0", 1)]
    [Arguments("Local", "3", "2", 3)]
    public async Task OnBrowserStack_TheLimit_IsTheSmallerOfTheTwo(string provider, string journeys, string sessions, int limit)
    {
        // Without Target:BaseUrl: the loader checks no key of BrowserStack, so the test needs no credential of it.
        var settings = Load(new Dictionary<string, string?>
        {
            ["UITESTS_Browser__Provider"] = provider,
            ["UITESTS_Journeys__MaxParallel"] = journeys,
            ["UITESTS_BrowserStack__MaxParallelSessions"] = sessions,
        });

        await Assert.That(JourneyLimit.Of(settings)).IsEqualTo(limit);
    }

    // The errors of the setup for the committed settings with a target and the given variables.
    private static List<string> ErrorsOf(params (string Key, string Value)[] variables)
    {
        return ErrorsOf(Load(Variables(variables)));
    }

    private static List<string> ErrorsOf(UiAutomationSettings settings)
    {
        var errors = new List<string>();
        new JourneyAutomationSetup().Validate(settings, errors);
        return errors;
    }

    // A target that the rules take (the addresses of a local platform), then the given variables (UITESTS_ is added to
    // each key).
    private static Dictionary<string, string?> Variables(params (string Key, string Value)[] variables)
    {
        var all = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["UITESTS_Target__BaseUrl"] = "http://localhost:5173",
            ["UITESTS_Target__ApiBaseUrl"] = "http://127.0.0.1:7071/api",
        };
        foreach (var (key, value) in variables)
        {
            all[UiAutomationSettingsLoader.EnvironmentPrefix + key] = value;
        }

        return all;
    }

    // The suite's testsettings.json and testsettings.dev.json alone, in memory (no testsettings.local.json of the
    // machine); no setup, so the loader runs only the library's checks, and the tests call the setup's Validate
    // themselves.
    private static UiAutomationSettings Load(IReadOnlyDictionary<string, string?> variables, string? profile = null)
    {
        var disk = new FileSystem();
        var fileSystem = new MockFileSystem();
        var folder = fileSystem.Path.Combine(fileSystem.Directory.GetCurrentDirectory(), "journeys");
        foreach (var name in new[] { "testsettings.json", "testsettings.dev.json" })
        {
            var committed = disk.File.ReadAllText(disk.Path.Combine(AppContext.BaseDirectory, name));
            fileSystem.AddFile(fileSystem.Path.Combine(folder, name), new MockFileData(committed));
        }

        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = folder,
            FileSystem = fileSystem,
            Profile = profile,
            EnvironmentVariables = variables,
        });
    }
}
