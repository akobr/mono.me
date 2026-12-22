using System.IO.Abstractions.TestingHelpers;
using _42.Platform.Automation.Shared.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Platform.Automation.Shared.UnitTests.Steps;

// The disposable project of both suites: the rule of the Owner, the surface, the report's property in the form of the
// key and the placeholder. A real scope without a browser, on a session over MockFileSystem whose browser provider
// would start only on the first lease of a browser (it never does here), with a fake surface.
public sealed class OrganizationStepsTests
{
    private const string Settings = """
        {
          "Target": {
            "BaseUrl": "http://localhost:5174",
            "SignIn": "None",
            "Organization": "acme",
            "Project": "billing",
            "View": "default"
          },
          "Users": {
            "Pool": [
              { "Email": "owner@example.test", "Roles": [ "Owner" ] },
              { "Email": "reader@example.test", "Roles": [ "Reader" ] }
            ]
          }
        }
        """;

    private const string Name = "at-20261222-101500-abcd-prj-1f2e-dolor-amet";

    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private readonly MockFileSystem files = new();

    [Fact]
    public async Task CreateDisposableProjectAsync_AsAnOwner_CreatesTheProject_ThenNamesItsKeyAndItsName()
    {
        await using var session = await StartAsync();
        var scope = await BeginAsync(session, PlatformRoles.Owner);
        var creator = new FakeProjectCreator(scope);
        var target = Target(session);
        using var cancellation = new CancellationTokenSource();

        var project = await new OrganizationSteps(scope, target, creator).CreateDisposableProjectAsync(Name, cancellation.Token);

        project.ShouldBe(new DisposableProject("acme", Name));
        project.Key.ShouldBe($"acme.{Name}");

        // The surface came first: nothing named the project before it was created.
        var call = creator.Calls.ShouldHaveSingleItem();
        call.Organization.ShouldBe("acme");
        call.Project.ShouldBe(Name);
        call.Token.ShouldBe(cancellation.Token);
        call.HadProperty.ShouldBeFalse();
        call.HadPlaceholder.ShouldBeFalse();

        scope.Properties[OrganizationSteps.DisposableProjectProperty].ShouldBe($"acme.{Name}");
        scope.Placeholders.Values["<disposable-project>"].ShouldBe(Name);
        scope.Placeholders.Normalize($"sform story set rst.x -p acme.{Name}").ShouldBe("sform story set rst.x -p <organization>.<disposable-project>");

        var report = await scope.EndAsync(TestOutcome.Passed);
        report.Properties["disposableProject"].ShouldBe($"acme.{Name}");
        session.Users.LeasedCount.ShouldBe(0);
    }

    [Fact]
    public async Task CreateDisposableProjectAsync_AsAnotherUser_Throws_AndCreatesNothing()
    {
        await using var session = await StartAsync();
        var scope = await BeginAsync(session, PlatformRoles.Reader);
        var creator = new FakeProjectCreator(scope);

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => new OrganizationSteps(scope, Target(session), creator).CreateDisposableProjectAsync(Name, TestContext.Current.CancellationToken));

        exception.Message.ShouldBe(
            $"A disposable project needs an Owner of Target:Organization 'acme', and {scope.User} is none; mark the test [UserRole(Role.Owner)].");
        creator.Calls.ShouldBeEmpty();
        scope.Properties.ShouldNotContainKey(OrganizationSteps.DisposableProjectProperty);
        scope.Placeholders.Values.ShouldNotContainKey("<disposable-project>");
        await scope.EndAsync(TestOutcome.Failed, exception);
    }

    [Fact]
    public async Task CreateDisposableProjectAsync_PassesTheSurfacesException_AsItIs_AndNamesNoProject()
    {
        await using var session = await StartAsync();
        var scope = await BeginAsync(session, PlatformRoles.Owner);
        var failure = new TimeoutException("The toast 'Project … created' did not show within 15000 ms.");
        var creator = new FakeProjectCreator(scope) { Failure = failure };

        var exception = await Should.ThrowAsync<TimeoutException>(
            () => new OrganizationSteps(scope, Target(session), creator).CreateDisposableProjectAsync(Name, TestContext.Current.CancellationToken));

        exception.ShouldBeSameAs(failure);
        creator.Calls.ShouldHaveSingleItem();
        scope.Properties.ShouldNotContainKey(OrganizationSteps.DisposableProjectProperty);
        scope.Placeholders.Values.ShouldNotContainKey("<disposable-project>");
        await scope.EndAsync(TestOutcome.Failed, exception);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task CreateDisposableProjectAsync_RefusesAnEmptyName(string name)
    {
        await using var session = await StartAsync();
        var scope = await BeginAsync(session, PlatformRoles.Owner);
        var creator = new FakeProjectCreator(scope);

        await Should.ThrowAsync<ArgumentException>(
            () => new OrganizationSteps(scope, Target(session), creator).CreateDisposableProjectAsync(name, TestContext.Current.CancellationToken));

        creator.Calls.ShouldBeEmpty();
        await scope.EndAsync(TestOutcome.Failed);
    }

    private static PlatformTargetSettings Target(AutomationSession session)
    {
        return session.Settings.Bind<PlatformTargetSettings>(PlatformTargetSettings.Section);
    }

    private static async Task<TestScope> BeginAsync(AutomationSession session, string role)
    {
        var test = new TestIdentity(
            "42.Platform.Automation.Shared.UnitTests/Sample.ProjectTests/Project_Create",
            "Project_Create",
            "Sample.ProjectTests",
            "Project_Create",
            "42.Platform.Automation.Shared.UnitTests",
            [],
            []);
        var scope = TestScope.Create(session, test, new TestScopeOptions { User = UserRequirement.WithRole(role), Browser = false });
        await scope.BeginAsync(TestContext.Current.CancellationToken);
        return scope;
    }

    private Task<AutomationSession> StartAsync()
    {
        files.AddFile(files.Path.Combine(BaseDirectory, "testsettings.json"), new MockFileData(Settings));
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });

        return AutomationSession.StartAsync(settings, new AutomationSessionOptions
        {
            FileSystem = files,
            RunId = "20261222-101500-abcd",
            Environment = new RunEnvironment(null, null, null, null, "runner"),
            TargetPlaceholders = loaded => loaded.Bind<PlatformTargetSettings>(PlatformTargetSettings.Section).Placeholders(),
            BrowserProviderStart = BrowserProviderStart.OnFirstLease,
            BrowserProviderFactory = (_, _) => throw new InvalidOperationException("No step of an organization opens a browser."),
        });
    }

    // Records each call with what the scope held at that moment.
    private sealed class FakeProjectCreator(TestScope scope) : IProjectCreator
    {
        public List<(string Organization, string Project, CancellationToken Token, bool HadProperty, bool HadPlaceholder)> Calls { get; } = [];

        public Exception? Failure { get; init; }

        public Task CreateProjectAsync(string organization, string project, CancellationToken cancellationToken)
        {
            Calls.Add((
                organization,
                project,
                cancellationToken,
                scope.Properties.ContainsKey(OrganizationSteps.DisposableProjectProperty),
                scope.Placeholders.Values.ContainsKey("<disposable-project>")));
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
    }
}
