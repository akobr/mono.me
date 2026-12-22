using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace _42.Testing.UI.Automation.Runtime.UnitTests;

// The set-up of a fixture that tests share (AutomationSession.SetUpSharedAsync), on the fakes of TargetCheckTests: a scope
// of its own with a leased user and no page, neither recorded nor reported, and one redacted message when it fails.
public sealed class SharedSetUpTests
{
    private const string Settings = """
        {
          "Target": { "BaseUrl": "https://admin.example.test", "SignIn": "None" },
          "Execution": { "Trace": "Off" },
          "Recording": { "Enabled": true },
          "Users": { "Pool": [ { "Email": "ada@example.test", "Password": "pool-password-1", "Roles": [ "Owner" ] } ] },
          "Reporting": { "Enabled": true, "Testiny": { "ApiKey": "key" } }
        }
        """;

    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    // As the base class of a fixture names it: <assembly>/<class>/<key>, its folder Fixtures.QueriesFixture/annotation-queries.
    private static readonly TestIdentity Fixture = new(
        "Sample/Sample.Fixtures.QueriesFixture/annotation-queries",
        "annotation-queries",
        "Sample.Fixtures.QueriesFixture",
        "annotation-queries",
        "Sample",
        [],
        []);

    private readonly MockFileSystem files = new();
    private readonly FakeTimeProvider time = new(TestData.Start);
    private readonly FakeBrowserProvider browserProvider = new() { Browser = new FakeRemoteBrowser().Object };
    private readonly FakeReporterProvider reporterProvider = new("Testiny");
    private readonly ListLogger logger = new();

    private string RunDirectory => files.Path.Combine(BaseDirectory, "TestResults", "artifacts", "20261031-142500-abcd");

    private string FixtureDirectory => files.Path.Combine(RunDirectory, "Fixtures.QueriesFixture", "annotation-queries");

    [Fact]
    public async Task SetUpSharedAsync_RunsTheSetUpAsAPoolUser_InTheFixturesFolder_AndReturnsTheUser_WithoutAReportOrARecording()
    {
        await using var session = await StartAsync();
        TestScope? seen = null;
        var leasedAtSetUp = -1;

        await session.SetUpSharedAsync(Fixture, UserRequirement.WithRole("Owner"), Limit, async (scope, token) =>
        {
            seen = scope;
            leasedAtSetUp = session.Users.LeasedCount;
            await scope.AttachTextAsync("made.txt", "rst.a", cancellationToken: token);
        });

        var scope = seen.ShouldNotBeNull();
        scope.Test.ShouldBe(Fixture);
        scope.User.Email.ShouldBe("ada@example.test");
        scope.UsesBrowser.ShouldBeFalse();
        scope.IsRecording.ShouldBeFalse();
        scope.Terminal.ShouldBeNull();
        leasedAtSetUp.ShouldBe(1);
        session.Users.LeasedCount.ShouldBe(0);
        files.Directory.GetFiles(FixtureDirectory).Select(path => files.Path.GetFileName(path)).ShouldBe(["made.txt"]);
        browserProvider.Acquired.ShouldBeEmpty();
        browserProvider.Completed.ShouldBe([Fixture]);
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Information && entry.Text.StartsWith("The shared fixture 'annotation-queries' was set up in 0.0 s with Users:Pool:0 (", StringComparison.Ordinal));

        await session.StopAsync();
        reporterProvider.Created.ShouldHaveSingleItem().Results.ShouldBeEmpty();
    }

    [Fact]
    public async Task SetUpSharedAsync_FailsWithOneMessage_ThatNamesTheFixtureTheTargetTheReasonAndItsFiles()
    {
        await using var session = await StartAsync();
        var failure = new InvalidOperationException("sform story set rst.a ended with 1.");

        var exception = await Should.ThrowAsync<SharedFixtureException>(() => session.SetUpSharedAsync(Fixture, UserRequirement.Any, Limit, async (scope, token) =>
        {
            await scope.AttachTextAsync("sform-1.txt", "signed in", cancellationToken: token);
            await scope.AttachTextAsync("sform-2.txt", "refused", cancellationToken: token);
            throw failure;
        }));

        exception.Message.ShouldBe(
            $"The shared fixture 'annotation-queries' (QueriesFixture) was not set up on https://admin.example.test: InvalidOperationException: sform story set rst.a ended with 1. Every test that reads it fails with this message, and a retry does not set it up again. Its sform-1.txt, sform-2.txt are in {FixtureDirectory}.");
        exception.IsBlocking.ShouldBeFalse();
        exception.InnerException.ShouldBeSameAs(failure);
        AutomationOutcomes.Refine(TestOutcome.Failed, exception).ShouldBe(TestOutcome.Failed);
        session.Users.LeasedCount.ShouldBe(0);
        browserProvider.Completed.ShouldBe([Fixture]);
    }

    [Fact]
    public async Task SetUpSharedAsync_ShowsTheSecretsOfTheSettingsAndOfAddSecret_AsStars_AndDropsTheExceptionThatHeldThem()
    {
        await using var session = await StartAsync();

        var exception = await Should.ThrowAsync<SharedFixtureException>(() => session.SetUpSharedAsync(Fixture, UserRequirement.Any, Limit, (scope, _) =>
        {
            scope.AddSecret("machine-secret-42");
            throw new InvalidOperationException("fill(\"pool-password-1\") for ada@example.test printed machine-secret-42");
        }));

        exception.Message.ShouldStartWith("The shared fixture 'annotation-queries' (QueriesFixture) was not set up on https://admin.example.test: InvalidOperationException: fill(\"***\") for *** printed ***. Every test");
        exception.InnerException.ShouldBeNull();
        exception.ToString().ShouldNotContain("pool-password-1");
        exception.ToString().ShouldNotContain("machine-secret-42");
        exception.ToString().ShouldNotContain("ada@example.test");
    }

    [Fact]
    public async Task SetUpSharedAsync_IsBlocking_WhenNoPoolUserHasTheRole_AndNeverRunsTheSetUp()
    {
        await using var session = await StartAsync();
        var called = false;

        var exception = await Should.ThrowAsync<SharedFixtureException>(() => session.SetUpSharedAsync(Fixture, UserRequirement.WithRole("Nobody"), Limit, (_, _) =>
        {
            called = true;
            return Task.CompletedTask;
        }));

        exception.Message.ShouldStartWith("The shared fixture 'annotation-queries' (QueriesFixture) was not set up on https://admin.example.test: UserLeaseException: No user of Users:Pool has ");
        exception.Message.ShouldEndWith("Every test that reads it fails with this message, and a retry does not set it up again.");
        exception.IsBlocking.ShouldBeTrue();
        AutomationOutcomes.IsBlocking(exception).ShouldBeTrue();
        AutomationOutcomes.Refine(TestOutcome.Failed, exception).ShouldBe(TestOutcome.Blocked);
        called.ShouldBeFalse();
    }

    // The limit ends the set-up's token; a set-up that passes it on throws its cancellation.
    [Fact]
    public async Task SetUpSharedAsync_EndsASetUpAtItsLimit_AsATimeout_WhenItThrowsTheCancellation()
    {
        await using var session = await StartAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var setUp = session.SetUpSharedAsync(Fixture, UserRequirement.Any, Limit, async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        });
        await started.Task;
        time.Advance(Limit);

        var exception = await Should.ThrowAsync<SharedFixtureException>(() => setUp);

        exception.Message.ShouldBe("The shared fixture 'annotation-queries' (QueriesFixture) was not set up on https://admin.example.test: TimeoutException: the set-up did not end within 120 s. Every test that reads it fails with this message, and a retry does not set it up again.");
        exception.IsBlocking.ShouldBeFalse();
        exception.InnerException.ShouldBeAssignableTo<OperationCanceledException>();
        session.Users.LeasedCount.ShouldBe(0);
    }

    // SformRunner kills a cancelled run and throws a timeout of its own: the limit still names the reason.
    [Fact]
    public async Task SetUpSharedAsync_EndsASetUpAtItsLimit_AsATimeout_WhateverItThrows()
    {
        await using var session = await StartAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var setUp = session.SetUpSharedAsync(Fixture, UserRequirement.Any, Limit, async (_, token) =>
        {
            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var registration = token.Register(() => cancelled.SetResult());
            started.SetResult();
            await cancelled.Task;
            throw new InvalidOperationException("sform story set rst.a was killed after 120 s.");
        });
        await started.Task;
        time.Advance(Limit);

        var exception = await Should.ThrowAsync<SharedFixtureException>(() => setUp);

        exception.Message.ShouldStartWith("The shared fixture 'annotation-queries' (QueriesFixture) was not set up on https://admin.example.test: TimeoutException: the set-up did not end within 120 s. Every test");
        exception.InnerException.ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task SetUpSharedAsync_ThrowsTheCancellationOfTheRun_AsItIs()
    {
        await using var session = await StartAsync();
        using var cancellation = new CancellationTokenSource();

        await Should.ThrowAsync<OperationCanceledException>(() => session.SetUpSharedAsync(
            Fixture,
            UserRequirement.Any,
            Limit,
            async (_, token) =>
            {
                await cancellation.CancelAsync();
                token.ThrowIfCancellationRequested();
            },
            cancellation.Token));

        session.Users.LeasedCount.ShouldBe(0);
        browserProvider.Completed.ShouldBe([Fixture]);
    }

    [Fact]
    public async Task SetUpSharedAsync_RefusesALimitThatIsNotPositive()
    {
        await using var session = await StartAsync();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => session.SetUpSharedAsync(Fixture, UserRequirement.Any, TimeSpan.Zero, (_, _) => Task.CompletedTask));
    }

    // The target check runs in the same kind of scope, so what its runs registered is redacted too.
    [Fact]
    public async Task TheTargetCheck_ShowsWhatItsScopeRegisteredWithAddSecret_AsStars()
    {
        var settings = Load();
        var options = Options();
        options.TargetCheck = (context, _) =>
        {
            context.Scope.AddSecret("machine-secret-42");
            throw new InvalidOperationException("sform printed machine-secret-42");
        };

        var exception = await Should.ThrowAsync<TargetCheckException>(() => AutomationSession.StartAsync(settings, options));

        exception.Message.ShouldBe("The target check failed: InvalidOperationException: sform printed ***");
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public void IsBlocking_ForASharedFixture_FollowsItsFlag()
    {
        AutomationOutcomes.IsBlocking(new SharedFixtureException("no user", isBlocking: true, null)).ShouldBeTrue();
        AutomationOutcomes.IsBlocking(new AggregateException(new SharedFixtureException("no browser", isBlocking: true, null))).ShouldBeTrue();
        AutomationOutcomes.IsBlocking(new SharedFixtureException("refused", isBlocking: false, new UserLeaseException("inner"))).ShouldBeFalse();
        AutomationOutcomes.Refine(TestOutcome.Failed, new SharedFixtureException("no user", isBlocking: true, null)).ShouldBe(TestOutcome.Blocked);
        AutomationOutcomes.Refine(TestOutcome.Failed, new SharedFixtureException("refused", isBlocking: false, null)).ShouldBe(TestOutcome.Failed);
    }

    private Task<AutomationSession> StartAsync()
    {
        return AutomationSession.StartAsync(Load(), Options());
    }

    private UiAutomationSettings Load()
    {
        files.AddFile(files.Path.Combine(BaseDirectory, "testsettings.json"), new MockFileData(Settings));
        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = BaseDirectory,
            FileSystem = files,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });
    }

    private AutomationSessionOptions Options()
    {
        return new AutomationSessionOptions
        {
            TestManagementProviders = [reporterProvider],
            FileSystem = files,
            TimeProvider = time,
            Logger = logger,
            RunId = "20261031-142500-abcd",
            Environment = new RunEnvironment(null, null, null, null, "runner"),
            BrowserProviderFactory = (_, _) => Task.FromResult<IBrowserProvider>(browserProvider),
        };
    }
}
