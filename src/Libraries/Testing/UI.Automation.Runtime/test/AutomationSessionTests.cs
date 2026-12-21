using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Access;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Storage;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace _42.Testing.UI.Automation.Runtime.UnitTests;

public sealed class AutomationSessionTests
{
    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private readonly MockFileSystem files = new();
    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly FakeBrowserProvider browserProvider = new();
    private readonly FakeReporterProvider reporterProvider = new("Testiny");

    [Fact]
    public async Task StartAsync_DescribesTheRun_AndWritesTheResultsFile()
    {
        var settings = Load("""
            {
              "Target": { "BaseUrl": "https://user:pw@admin.example.test", "SignIn": "None" },
              "Execution": { "Seed": 1234 },
              "Users": { "Pool": [ { "Email": "ada@example.test" } ] },
              "Reporting": { "Enabled": true, "RunName": "Nightly {Date} {Engine} {Branch} {Sha7}", "Testiny": { "ApiKey": "key" } }
            }
            """);
        var planned = TestData.Identity("Planned", new TestCaseLink("1", null));

        await using var session = await Start(settings, planned);

        session.RunId.ShouldBe("20261031-142500-abcd");
        session.Seed.ShouldBe(1234);
        session.SignInFlow.ShouldBeNull();
        session.StorageStates.ShouldBeNull();
        session.Run.Name.ShouldBe("Nightly 2026-10-31 chromium feat/424-133 268a67a");
        session.Run.Properties[TestRunProperties.Target].ShouldBe("https://admin.example.test/");
        session.Run.Properties[TestRunProperties.Seed].ShouldBe("1234");
        session.Run.Properties[TestRunProperties.BrowserVersion].ShouldBe("142.0");
        session.Run.Properties[TestRunProperties.BuildUrl].ShouldBe("https://github.com/akobr/mono.me/actions/runs/1");
        session.Run.Properties[TestRunProperties.PlaywrightVersion].ShouldBe(AutomationSession.PlaywrightVersion);
        session.Run.Description.ShouldNotBeNull().ShouldContain("| Seed | 1234 |");
        session.Run.Description.ShouldNotContain("pw");
        session.RunDirectory.ShouldBe(files.Path.Combine(BaseDirectory, "TestResults", "artifacts", "20261031-142500-abcd"));
        files.File.ReadAllLines(files.Path.Combine(session.RunDirectory, ResultsFile.FileName)).ShouldHaveSingleItem().ShouldContain("\"kind\":\"run\"");

        var reporter = reporterProvider.Created.ShouldHaveSingleItem();
        reporter.StartedRun.ShouldBeSameAs(session.Run);
        reporter.PlannedTests.ShouldHaveSingleItem().ShouldBe(planned);
        reporterProvider.Section.ShouldNotBeNull()["ApiKey"].ShouldBe("key");
    }

    [Fact]
    public async Task StartAsync_HandsTheProvidersTheRunsConfiguration_AndTheConsumersServices()
    {
        var settings = Load("""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" },
              "Reporting": { "Enabled": true, "UnmappedTests": "Warn", "Testiny": { "ApiKey": "key" } }
            }
            """);
        var options = Options();
        var logger = new Mock<ILogger>();
        options.Logger = logger.Object;
        var consumerServices = new Mock<IServiceProvider>();
        consumerServices.Setup(services => services.GetService(typeof(TimeProvider))).Returns(time);
        options.Services = consumerServices.Object;

        await using var session = await AutomationSession.StartAsync(settings, options);

        var services = reporterProvider.Services.ShouldNotBeNull();
        var configuration = services.GetService(typeof(IConfiguration)).ShouldBeAssignableTo<IConfiguration>().ShouldNotBeNull();
        configuration["Reporting:UnmappedTests"].ShouldBe("Warn");
        services.GetService(typeof(TimeProvider)).ShouldBeSameAs(time);
        services.GetService(typeof(ILoggerFactory)).ShouldBeAssignableTo<ILoggerFactory>().ShouldNotBeNull().CreateLogger("Testiny").ShouldBeSameAs(logger.Object);
    }

    [Fact]
    public async Task StartAsync_UsesTheFirstSignInFlow_WhenTargetSignInIsUnset()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test" } }""");
        var flow = new FakeSignInFlow("AuthKit");

        await using var session = await Start(settings, signInFlows: [flow, new FakeSignInFlow("Other")]);

        session.SignInFlow.ShouldBeSameAs(flow);
        session.StorageStates.ShouldNotBeNull().Flow.ShouldBeSameAs(flow);
        reporterProvider.Created.ShouldBeEmpty();
    }

    [Fact]
    public async Task StartAsync_FailsInSkipMode()
    {
        var settings = Load("{}");

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => Start(settings));

        exception.Message.ShouldStartWith("UITESTS_Target__BaseUrl is not configured.");
    }

    [Fact]
    public async Task StartAsync_FailsForAReporterThatRefusesItsSettings_AndClosesTheBrowsers()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Reporting": { "Enabled": true, "Testiny": { "ProjectId": 1 } } }""");

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => Start(settings));

        exception.Message.ShouldBe("Reporting:Testiny: ApiKey is required.");
        browserProvider.Disposed.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_DisposesTheReportersItCreated_WhenALaterProviderRefusesItsSettings()
    {
        var other = new FakeReporterProvider("Other");
        var settings = Load("""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" },
              "Reporting": { "Enabled": true, "Systems": [ "Testiny", "Other" ], "Testiny": { "ApiKey": "key" }, "Other": { "ProjectId": 1 } }
            }
            """);
        var options = Options();
        options.TestManagementProviders = [reporterProvider, other];

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => AutomationSession.StartAsync(settings, options));

        exception.Message.ShouldBe("Reporting:Other: ApiKey is required.");
        var created = reporterProvider.Created.ShouldHaveSingleItem();
        created.Disposed.ShouldBeTrue();
        created.StartedRun.ShouldBeNull();
        browserProvider.Disposed.ShouldBeTrue();
    }

    [Fact]
    public async Task StartAsync_FailsForAPoolThatCannotLease_BeforeABrowserOrAReporterStarts()
    {
        var settings = new UiAutomationSettings
        {
            Target = new TargetSettings { BaseUrl = "https://admin.example.test", SignIn = TargetSettings.NoSignIn },
            Users = new UsersSettings { Pool = [new PoolUserSettings { Email = " " }] },
            Reporting = new ReportingSettings { Enabled = true },
        };
        var options = Options();
        var launched = false;
        options.BrowserProviderFactory = (_, _) =>
        {
            launched = true;
            return Task.FromResult<IBrowserProvider>(browserProvider);
        };

        await Should.ThrowAsync<ArgumentException>(() => AutomationSession.StartAsync(settings, options));

        launched.ShouldBeFalse();
        reporterProvider.Created.ShouldBeEmpty();
    }

    [Fact]
    public async Task StartAsync_GivesTheProvidersTheRecordingStore_WhenRecordingStoreIsConfigured()
    {
        var settings = Load("""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" },
              "Reporting": { "Enabled": true, "Testiny": { "ApiKey": "key" } },
              "Recording": { "Store": { "Kind": "Folder", "Folder": { "Path": "recordings" } } }
            }
            """);

        await using var session = await Start(settings);

        var store = session.RecordingStore.ShouldBeOfType<FolderRecordingStore>();
        store.Root.ShouldBe(files.Path.Combine(BaseDirectory, "recordings"));
        reporterProvider.Services.ShouldNotBeNull().GetService(typeof(IRecordingStore)).ShouldBeSameAs(store);
    }

    [Fact]
    public async Task StartAsync_GivesTheProvidersNoRecordingStore_WithoutRecordingStore()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Reporting": { "Enabled": true, "Testiny": { "ApiKey": "key" } } }""");

        await using var session = await Start(settings);

        session.RecordingStore.ShouldBeNull();
        reporterProvider.Services.ShouldNotBeNull().GetService(typeof(IRecordingStore)).ShouldBeNull();
    }

    [Fact]
    public async Task StartAsync_FailsForASystemNoProviderHas()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Reporting": { "Enabled": true, "Systems": [ "TestRail" ] } }""");

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => Start(settings));

        exception.Message.ShouldBe("Reporting:Systems names 'TestRail', but no reporter provider is registered for it; registered: Testiny.");
    }

    [Fact]
    public async Task StartAsync_FailsForAnUnknownDevice()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Browser": { "Device": "Nokia 3310" } }""");

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => Start(settings));

        exception.Message.ShouldBe("Browser:Device 'Nokia 3310' is not a Playwright device descriptor.");
        browserProvider.Disposed.ShouldBeTrue();
    }

    // The names of the setup read the session's settings once, at the start; an empty value names nothing.
    [Fact]
    public async Task StartAsync_ReadsTheNamesOfTheTarget_FromTheSetup_WithoutEmptyValues()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None", "Organization": "acme" } }""");
        var options = Options();
        options.TargetPlaceholders = AutomationSessionOptions.FromSetup(new NamedSetup()).TargetPlaceholders;

        await using var session = await AutomationSession.StartAsync(settings, options);

        session.TargetPlaceholders.ShouldBe(new Dictionary<string, string> { ["organization"] = "acme", ["project"] = "admin.example.test" });
    }

    [Theory]
    [InlineData("<project>", "'<project>' is no placeholder name")]
    [InlineData("2nd", "'2nd' is no placeholder name")]
    [InlineData("seed", "'seed' is a field of the run in input.json already (runId, seed, testSeed, profile, target, user).")]
    [InlineData("RunId", "'RunId' is a field of the run in input.json already")]
    [InlineData("base-url", "'base-url' is a placeholder every scope registers itself (run, base-url, user).")]
    [InlineData("User", "'User' is a field of the run in input.json already")]
    public async Task StartAsync_FailsForAWrongNameOfTheTarget_BeforeABrowserStarts(string name, string expected)
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" } }""");
        var options = Options();
        var launched = false;
        options.BrowserProviderFactory = (_, _) =>
        {
            launched = true;
            return Task.FromResult<IBrowserProvider>(browserProvider);
        };
        options.TargetPlaceholders = _ => new Dictionary<string, string> { [name] = "acme" };

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => AutomationSession.StartAsync(settings, options));

        exception.Errors.ShouldHaveSingleItem().ShouldStartWith($"IUiAutomationSetup.TargetPlaceholders: {expected}");
        launched.ShouldBeFalse();
    }

    [Fact]
    public async Task StartAsync_HandsTheProviderTheRunValues_AndThePlannedTests()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Browser": { "Device": "Pixel 7" } }""");
        var planned = TestData.Identity("Planned");
        var devices = new DeviceCatalog(new Dictionary<string, Microsoft.Playwright.BrowserNewContextOptions> { ["Pixel 7"] = new() });
        BrowserProviderContext? received = null;
        var options = Options();
        options.PlannedTests = [planned];
        options.BrowserProviderFactory = (context, _) =>
        {
            received = context;
            return Task.FromResult<IBrowserProvider>(new FakeBrowserProvider(devices));
        };

        await using var session = await AutomationSession.StartAsync(settings, options);

        received.ShouldNotBeNull();
        received.Settings.ShouldBeSameAs(settings);
        received.PlannedTests.ShouldHaveSingleItem().ShouldBe(planned);
        received.Run.RunId.ShouldBe("20261031-142500-abcd");
        received.Run.Engine.ShouldBe("chromium");
        received.Run.Device.ShouldBe("Pixel 7");
        received.Run.Branch.ShouldBe("feat/424-133");
        received.Run.BuildNumber.ShouldBe("1");
        received.Run.Machine.ShouldBe("runner");
        session.Run.Properties[TestRunProperties.Device].ShouldBe("Pixel 7");
    }

    // Right after the run directory, before the browser and the target check; the session adds the seed it uses.
    [Fact]
    public async Task StartAsync_WritesThePlan_WithTheFixedSeed()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Execution": { "Seed": 1234 } }""");
        var options = Options();
        options.Plan = RunPlan.Create("Suite", "/**[Category=Elementary]", null, [new PlannedTest("Tests/A", ["Elementary"], new Dictionary<string, IReadOnlyList<string>>(), Reported: true)]);

        await using var session = await AutomationSession.StartAsync(settings, options);

        var plan = RunPlanFile.Read(files, files.Path.Combine(session.RunDirectory, RunPlanFile.FileName));
        plan.Seed.ShouldBe(new PlanSeed(1234, Fixed: true));
        plan.Filter.ShouldBe("/**[Category=Elementary]");
        plan.Tests.ShouldHaveSingleItem().Id.ShouldBe("Tests/A");
    }

    [Fact]
    public async Task StartAsync_WritesThePlan_WithTheSeedItDrew()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" } }""");
        var options = Options();
        options.Plan = RunPlan.Create("Suite", null, null, []);

        await using var session = await AutomationSession.StartAsync(settings, options);

        RunPlanFile.Read(files, files.Path.Combine(session.RunDirectory, RunPlanFile.FileName)).Seed.ShouldBe(new PlanSeed(session.Seed, Fixed: false));
    }

    [Fact]
    public async Task StartAsync_WritesNoPlan_WithoutOne()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" } }""");

        await using var session = await Start(settings);

        files.FileExists(files.Path.Combine(session.RunDirectory, RunPlanFile.FileName)).ShouldBeFalse();
    }

    [Fact]
    public async Task CreateReport_BlocksATestWithoutAUser_AndAddsTheSessionProperties()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" }, "Execution": { "Seed": 7 } }""");
        await using var session = await Start(settings);

        var report = session.CreateReport(
            TestData.Identity("Test"),
            TestOutcome.Failed,
            TestData.Start,
            TimeSpan.FromSeconds(2),
            attempt: 2,
            new UserLeaseException("No free user with role Owner within 120 s; the pool has 1, 1 leased."),
            properties: new Dictionary<string, string> { [TestRunProperties.User] = "u-12345678" });

        report.Outcome.ShouldBe(TestOutcome.Blocked);
        report.Failure.ShouldNotBeNull().ExceptionType.ShouldBe(typeof(UserLeaseException).FullName);
        report.Properties[TestRunProperties.Seed].ShouldBe("7");
        report.Properties[TestRunProperties.Attempt].ShouldBe("2");
        report.Properties[TestRunProperties.Engine].ShouldBe("chromium");
        report.Properties[TestRunProperties.User].ShouldBe("u-12345678");
        report.Output.ShouldBeNull();
    }

    // A Playwright call log keeps what a fill typed; no report shows a secret of the settings or a pool user's e-mail.
    [Fact]
    public async Task CreateReport_ShowsTheSecretsOfTheSettingsAndThePoolEmails_AsStars()
    {
        var settings = Load("""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" },
              "Users": { "Pool": [ { "Email": "ada@example.test", "Password": "pool-password-1" }, { "Email": "grace@example.test", "Password": " pool-password-2\n" } ] },
              "BrowserStack": { "AccessKey": "bs-access-key" },
              "Reporting": { "Testiny": { "ApiKey": "testiny-api-key" } }
            }
            """);
        await using var session = await Start(settings);
        var exception = new InvalidOperationException(
            "fill(\"pool-password-1\") as ada@example.test, then pool-password-2 of grace@example.test, with bs-access-key and testiny-api-key",
            new TimeoutException("inner: pool-password-1"));

        var failed = session.CreateReport(TestData.Identity("Leaks"), TestOutcome.Failed, TestData.Start, TimeSpan.Zero, 1, exception, output: "typed pool-password-1");
        var skipped = session.CreateReport(TestData.Identity("Skips"), TestOutcome.Skipped, TestData.Start, TimeSpan.Zero, 1, new InvalidOperationException("no bs-access-key"));

        var failure = failed.Failure.ShouldNotBeNull();
        failure.Message.ShouldBe("fill(\"***\") as ***, then *** of ***, with *** and ***");
        var stackTrace = failure.StackTrace.ShouldNotBeNull();
        stackTrace.ShouldContain("inner: ***");
        foreach (var secret in new[] { "pool-password", "ada@", "grace@", "bs-access-key", "testiny-api-key" })
        {
            stackTrace.ShouldNotContain(secret);
        }

        failed.Output.ShouldBe("typed ***");
        skipped.Failure.ShouldNotBeNull().Message.ShouldBe("no ***");
        session.Redact("Users:Pool:0 (ada@example.test)").ShouldBe("Users:Pool:0 (***)");
    }

    [Fact]
    public async Task CreateReport_KeepsOnlyTheReasonOfASkip()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" } }""");
        await using var session = await Start(settings);

        var report = session.CreateReport(
            TestData.Identity("Skipped"),
            TestOutcome.Skipped,
            TestData.Start,
            TimeSpan.Zero,
            attempt: 1,
            new InvalidOperationException("Requires Browser:Provider BrowserStack; the run uses Local."));

        report.Outcome.ShouldBe(TestOutcome.Skipped);
        report.Failure.ShouldBe(new TestFailure("Requires Browser:Provider BrowserStack; the run uses Local.", null, null, null, null));
    }

    [Fact]
    public async Task StopAsync_CompletesTheReportersWithTheSettingsWarnings_AndClosesTheBrowsers()
    {
        var settings = Load("""
            {
              "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" },
              "Users": { "Pool": [ { "Email": "ada@example.test" } ] },
              "Reporting": { "Enabled": true, "Testiny": { "ApiKey": "key" } }
            }
            """);
        var session = await Start(settings);

        session.Report(session.CreateReport(TestData.Identity("Passes"), TestOutcome.Passed, TestData.Start, TimeSpan.FromSeconds(1), 1));
        var summary = await session.StopAsync();

        summary.Passed.ShouldBe(1);
        summary.Warnings.ShouldContain("Execution:MaxParallelTests 4 is more than the 1 users of Users:Pool; lowered to 1.");
        reporterProvider.Created.ShouldHaveSingleItem().CompletedSummary.ShouldNotBeNull().Passed.ShouldBe(1);
        browserProvider.Disposed.ShouldBeTrue();
        (await session.StopAsync()).ShouldBeSameAs(summary);
    }

    [Fact]
    public async Task Report_TellsTheBrowserProviderThatTheTestIsDone_AndSurvivesItsFailure()
    {
        var settings = Load("""{ "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" } }""");
        await using var session = await Start(settings);
        var skipped = TestData.Identity("Skipped");
        var blocked = TestData.Identity("Blocked");

        session.Report(session.CreateReport(skipped, TestOutcome.Skipped, TestData.Start, TimeSpan.Zero, 1, new InvalidOperationException("Requires WebKit.")));
        browserProvider.FailCompleted = new InvalidOperationException("Boom");
        session.Report(session.CreateReport(blocked, TestOutcome.Blocked, TestData.Start, TimeSpan.Zero, 1));

        browserProvider.Completed.ShouldBe([skipped, blocked]);
        var summary = await session.StopAsync();
        summary.Skipped.ShouldBe(1);
        summary.Blocked.ShouldBe(1);
    }

    [Fact]
    public async Task ReplayAsync_SendsAResultsFileThroughTheReporters()
    {
        var resultsPath = files.Path.Combine(BaseDirectory, "old", ResultsFile.FileName);
        var file = new ResultsFile(files, resultsPath);
        var planned = TestData.Identity("Replayed", new TestCaseLink("9", null));
        file.WriteRun(TestData.Run("20261030-101010-wxyz"), [planned]);
        file.Append(TestData.Report(planned, TestOutcome.Failed));
        var settings = Load("""{ "Reporting": { "Enabled": true, "ReplayFile": "old/results.jsonl", "Testiny": { "ApiKey": "key" } } }""");

        var result = await AutomationSession.ReplayAsync(settings, Options());

        result.Results.ShouldBe(1);
        result.Summary.Failed.ShouldBe(1);
        result.RunUrls["Testiny"].ShouldBe(new Uri("https://reports.example.test/runs/20261030-101010-wxyz"));
        var reporter = reporterProvider.Created.ShouldHaveSingleItem();
        reporter.StartedRun.ShouldNotBeNull().RunId.ShouldBe("20261030-101010-wxyz");
        reporter.Results.ShouldHaveSingleItem().Test.MethodName.ShouldBe("Replayed");
        reporter.Disposed.ShouldBeTrue();
    }

    [Fact]
    public async Task ReplayAsync_NamesAMissingFile()
    {
        var settings = Load("""{ "Reporting": { "Enabled": true, "ReplayFile": "missing.jsonl", "Testiny": { "ApiKey": "key" } } }""");

        var exception = await Should.ThrowAsync<UiAutomationSettingsException>(() => AutomationSession.ReplayAsync(settings, Options()));

        exception.Message.ShouldBe($"Reporting:ReplayFile {files.Path.Combine(BaseDirectory, "missing.jsonl")} does not exist.");
    }

    [Fact]
    public void NewRunId_IsTheTimeAndFourCharacters()
    {
        AutomationSession.NewRunId(TestData.Start, new Random(1)).ShouldMatch("^20261031-142500-[a-z0-9]{4}$");
    }

    private UiAutomationSettings Load(string json)
    {
        files.AddFile(files.Path.Combine(BaseDirectory, "testsettings.json"), new MockFileData(json));
        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });
    }

    private Task<AutomationSession> Start(UiAutomationSettings settings, TestIdentity? planned = null, IReadOnlyList<ISignInFlow>? signInFlows = null)
    {
        var options = Options();
        options.PlannedTests = planned is null ? [] : [planned];
        options.SignInFlows = signInFlows ?? [];
        return AutomationSession.StartAsync(settings, options);
    }

    private AutomationSessionOptions Options()
    {
        return new AutomationSessionOptions
        {
            TestManagementProviders = [reporterProvider],
            FileSystem = files,
            TimeProvider = time,
            RunId = "20261031-142500-abcd",
            TestEngine = "xUnit",
            Environment = new RunEnvironment("feat/424-133", "268a67a2e4f1c0de", "1", "https://github.com/akobr/mono.me/actions/runs/1", "runner"),
            BrowserProviderFactory = (_, _) => Task.FromResult<IBrowserProvider>(browserProvider),
        };
    }
}
