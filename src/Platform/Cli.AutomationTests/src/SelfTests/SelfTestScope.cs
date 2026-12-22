using System.IO.Abstractions;
using System.Text;
using _42.Platform.Cli.Automation.Access;
using _42.Platform.Cli.Automation.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// A real session and scope for the self tests of the code that runs sform in a scope (SformSession and its step
// classes): the suite's committed testsettings.json in a temporary folder, with Target:BaseUrl at a stub of the API, the
// sign-in None and the artifacts in the folder. The suite's own settings matter: a session sets Playwright's timeout of
// expectations for the whole process. No user is leased and no browser starts. At the end the folder and the run's homes
// and working directories (<temp>/sform-automation/<run id>) are deleted.
internal sealed class SelfTestScope : IAsyncDisposable
{
    private readonly string root;
    private readonly AutomationSession session;
    private bool ended;

    private SelfTestScope(IFileSystem fileSystem, string root, AutomationSession session, TestScope scope)
    {
        FileSystem = fileSystem;
        this.root = root;
        this.session = session;
        Scope = scope;
    }

    public IFileSystem FileSystem { get; }

    public TestScope Scope { get; }

    // The folder of the scope's attachments and output.json.
    public string Artifacts => Scope.Artifacts.Directory;

    public static async Task<SelfTestScope> StartAsync(string apiUrl, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        IFileSystem fileSystem = new FileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "sform-scope-" + Guid.NewGuid().ToString("N")[..12]);
        fileSystem.Directory.CreateDirectory(root);
        try
        {
            fileSystem.File.Copy(fileSystem.Path.Combine(AppContext.BaseDirectory, "testsettings.json"), fileSystem.Path.Combine(root, "testsettings.json"));
            var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
            {
                BaseDirectory = root,
                FileSystem = fileSystem,
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    ["UITESTS_Target__BaseUrl"] = apiUrl,
                    ["UITESTS_Target__SignIn"] = "None",
                    ["UITESTS_Execution__ArtifactsPath"] = fileSystem.Path.Combine(root, "artifacts"),
                },
            });
            var session = await AutomationSession.StartAsync(settings, new AutomationSessionOptions
            {
                FileSystem = fileSystem,
                RunId = "20261222-101500-" + Guid.NewGuid().ToString("N")[..4],
                Environment = new RunEnvironment(null, null, null, null, "selftest"),
                BrowserProviderStart = BrowserProviderStart.OnFirstLease,
                BrowserProviderFactory = (_, _) => throw new InvalidOperationException("A self test of a scope opens no browser."),
                TargetPlaceholders = new CliAutomationSetup().TargetPlaceholders,
            });

            var test = new TestIdentity($"{nameof(SelfTestScope)}/{name}", name, typeof(SelfTestScope).FullName!, name, "selftest", [], []);
            var scope = TestScope.Create(session, test, new TestScopeOptions { LeaseUser = false, Browser = false });
            await scope.BeginAsync();
            return new SelfTestScope(fileSystem, root, session, scope);
        }
        catch
        {
            fileSystem.Directory.Delete(root, recursive: true);
            throw;
        }
    }

    // An API key machine of the organization selftest and its project editor, against the stub; the key is no secret of
    // any target. view: STORYTELLER_VIEW, the view of the machine's commands.
    public static MachineCredentials MachineOf(string apiUrl, string view)
    {
        var segment = Convert.ToBase64String(Encoding.UTF8.GetBytes("selftest:editor:m-selftest")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return MachineCredentials.ForApiKey($"2s.{segment}.not-a-secret-of-any-target", apiUrl, "selftest.editor", view, "m-selftest");
    }

    // Ends the scope, which builds and writes output.json, and returns the file's text.
    public async Task<string> EndAsync(TestOutcome outcome = TestOutcome.Passed)
    {
        ended = true;
        await Scope.EndAsync(outcome, report: false);
        return await FileSystem.File.ReadAllTextAsync(FileSystem.Path.Combine(Artifacts, OutputModelFile.FileName));
    }

    public async ValueTask DisposeAsync()
    {
        if (!ended)
        {
            await Scope.EndAsync(TestOutcome.Passed, report: false);
        }

        await session.DisposeAsync();
        SformHomes.RemoveDirectory(SformHomes.RunRoot(FileSystem, session.RunId), FileSystem);
        SformHomes.RemoveDirectory(root, FileSystem);
    }
}
