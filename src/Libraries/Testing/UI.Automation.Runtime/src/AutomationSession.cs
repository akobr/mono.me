using System.IO.Abstractions;
using System.Runtime.ExceptionServices;
using _42.Testing.UI.Automation.Runtime.Access;
using _42.Testing.UI.Automation.Runtime.Artifacts;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Recording.Review;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Storage;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime;

// One run of a UI suite, engine-neutral: the engine adapter starts it once before the first test and stops it after
// the last. It holds the run id (yyyyMMdd-HHmmss-xxxx) and the data seed, the browser provider, the context options,
// the user pool, the cached sign-ins and the reporting dispatcher. Start fails fast: unknown sign-in flow, a pool that
// cannot lease, browsers that do not launch (with BrowserProviderStart.WithSession, the default; with OnFirstLease the
// provider starts at the first browser a scope asks for), an unknown device, a reporter that refuses its settings or a
// target the setup's check refuses (AutomationSessionOptions.TargetCheck) stop the run before any test, and before a
// reporter creates a run; a failure after the reporters started completes their runs and disposes them. No static
// state of its own (the adapter keeps the current session), but Playwright's Expect timeout is process-wide: run one
// session per process at a time. Every report it creates, and the message of a failed target check or shared fixture,
// shows the settings' secrets and the pool users' e-mails as *** (Redact). The target check and the set-up of a fixture
// that tests share (SetUpSharedAsync) run in scopes of their own, which are neither recorded nor reported.
public sealed class AutomationSession : IAsyncDisposable
{
    // recordings.jsonl: the recordings a run published (Recording:Publish), one line per case of each test, with the
    // test's variant.
    public const string RecordingLogFileName = "recordings.jsonl";

    // reviews.jsonl: the QA reviews of a run's recordings (Recording:Review), one line per case of each test, with the
    // test's variant.
    public const string ReviewLogFileName = "reviews.jsonl";

    private const string RunIdCharacters = "abcdefghijklmnopqrstuvwxyz0123456789";

    private static readonly System.Text.Json.JsonSerializerOptions LogJsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    private readonly object stopGate = new();
    private readonly Func<string?, string> redact;
    private Task<TestRunSummary>? stopping;

    private AutomationSession(
        UiAutomationSettings settings,
        string runId,
        int seed,
        DateTimeOffset startedAt,
        string runDirectory,
        TestRunDescriptor run,
        IBrowserProvider browserProvider,
        ContextOptionsFactory contextOptions,
        ISignInFlow? signInFlow,
        UserPool users,
        ReportingDispatcher reporting,
        IFileSystem fileSystem,
        TimeProvider timeProvider,
        ILogger logger)
    {
        Settings = settings;
        RunId = runId;
        Seed = seed;
        StartedAt = startedAt;
        RunDirectory = runDirectory;
        Run = run;
        BrowserProvider = browserProvider;
        ContextOptions = contextOptions;
        SignInFlow = signInFlow;
        StorageStates = signInFlow is null ? null : new StorageStateCache(signInFlow, logger);
        Users = users;
        Reporting = reporting;
        FileSystem = fileSystem;
        TimeProvider = timeProvider;
        Logger = logger;
        redact = SettingsRedaction.CreateRedactor(settings, includeEmails: true);
    }

    // The version of the Microsoft.Playwright client, e.g. 1.63.0.
    public static string PlaywrightVersion { get; } = typeof(IPlaywright).Assembly.GetName().Version is { } version
        ? $"{version.Major}.{version.Minor}.{version.Build}"
        : "unknown";

    public UiAutomationSettings Settings { get; }

    public string RunId { get; }

    // The session seed of the generated data (Execution:Seed, or random); logged at start.
    public int Seed { get; }

    public DateTimeOffset StartedAt { get; }

    // <ArtifactsPath>/<RunId>: plan.json (AutomationSessionOptions.Plan), results.jsonl and the artifacts of every test.
    public string RunDirectory { get; }

    public TestRunDescriptor Run { get; }

    public IBrowserProvider BrowserProvider { get; }

    public ContextOptionsFactory ContextOptions { get; }

    public UserPool Users { get; }

    // Null for Target:SignIn None: contexts start without a signed-in state.
    public ISignInFlow? SignInFlow { get; }

    public StorageStateCache? StorageStates { get; }

    public ReportingDispatcher Reporting { get; }

    public IFileSystem FileSystem { get; }

    public TimeProvider TimeProvider { get; }

    public ILogger Logger { get; }

    // The names of the target (IUiAutomationSetup.TargetPlaceholders), without empty values: each a placeholder of every
    // scope and a field of the run in input.json.
    public IReadOnlyDictionary<string, string> TargetPlaceholders { get; private set; } = new Dictionary<string, string>();

    // In recording mode, the steps of the cases the tests link (for the expected results of their chapter cards); null
    // otherwise, and when no configured test management provider of the setup reads cases (ITestCaseStepSourceProvider).
    public TestCaseStepCatalog? CaseSteps { get; private set; }

    // The store of Recording:Store, which the providers get as IRecordingStore; null when it is not configured.
    public IRecordingStore? RecordingStore { get; private set; }

    // Recording:Tests: the tests the run records; null records every test.
    public RecordingSelection? RecordingSelection { get; private set; }

    // Recording:Publish: where each recording of a test that passed goes; empty otherwise.
    public IReadOnlyList<ITestRecordingPublisher> RecordingPublishers { get; private set; } = [];

    // Recording:Review:Enabled: who reviews each recording of a test that passed (null: the checks only, see
    // ReviewerUnavailable), and whether the run reviews at all.
    public IRecordingReviewer? RecordingReviewer { get; private set; }

    public bool ReviewsRecordings { get; private set; }

    // Why no reviewer judges the recordings of a reviewing run; in each review's error.
    public string? ReviewerUnavailable { get; private set; }

    // Appends the review of a test to reviews.jsonl of the run directory, one line per case: the test (<Class>.<Method>),
    // its variant (null for a test without JSON models), the case, its verdict, counts and summary, the steps with gaps,
    // the reviewer and why it did not judge.
    // Each line passes through redact (the scope's, so its AddSecret values are masked too).
    public void LogReview(TestIdentity test, RecordingReviewFile review, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(review);

        var path = FileSystem.Path.Combine(RunDirectory, ReviewLogFileName);
        var lines = review.Cases.Select(reviewed => ReviewLine(test, review, reviewed)).Select(line => redact is null ? Redact(line) : redact(line)).ToList();
        lock (stopGate)
        {
            FileSystem.File.AppendAllLines(path, lines);
        }
    }

    // Appends the recordings published for a test to recordings.jsonl of the run directory, one line per case: the test
    // (<Class>.<Method>, as the recording tools join it), its variant (null for a test without JSON models; the variants
    // of a case have a set each), the system, the case, the title of the set, its files and whether it was there already.
    public void LogPublications(TestIdentity test, IReadOnlyList<RecordingPublication> publications)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(publications);

        var path = FileSystem.Path.Combine(RunDirectory, RecordingLogFileName);
        var lines = publications.Select(publication => System.Text.Json.JsonSerializer.Serialize(new
        {
            test = RecordingSelection.NameOf(test),
            variant = test.Variant,
            system = publication.System,
            @case = publication.CaseId,
            title = publication.Title,
            files = publication.Files,
            alreadyPublished = publication.AlreadyPublished,
            error = publication.Error,
        }));
        lock (stopGate)
        {
            FileSystem.File.AppendAllLines(path, lines);
        }
    }

    // Throws InvalidOperationException in skip mode (no Target:BaseUrl) and UiAutomationSettingsException for settings
    // that cannot run.
    public static async Task<AutomationSession> StartAsync(
        UiAutomationSettings settings,
        AutomationSessionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.IsConfigured)
        {
            throw new InvalidOperationException($"{UiAutomationSettings.NotConfiguredReason(null)} The session cannot start; the engine adapter skips the tests instead.");
        }

        options ??= new AutomationSessionOptions();
        var logger = options.Logger ?? NullLogger.Instance;
        var fileSystem = options.FileSystem ?? new FileSystem();
        var timeProvider = options.TimeProvider ?? TimeProvider.System;

        var signInFlow = SettingsValidator.ResolveSignInFlow(settings.Target, options.SignInFlows);
        var users = UserPool.FromSettings(settings.Users, timeProvider);
        var seed = settings.Execution.Seed ?? SeededData.NewSessionSeed();
        var startedAt = timeProvider.GetUtcNow();
        var runId = options.RunId ?? NewRunId(timeProvider.GetLocalNow());
        var runDirectory = fileSystem.Path.Combine(settings.ResolvePath(settings.Execution.ArtifactsPath), runId);
        fileSystem.Directory.CreateDirectory(runDirectory);

        // Before the browser and the target check, so a run whose start fails still says what it wanted to run.
        if (options.Plan is { } plan)
        {
            RunPlanFile.WriteForRun(settings, plan with { Seed = new PlanSeed(seed, settings.Execution.Seed is not null) }, runDirectory, fileSystem, logger);
        }

        // Before the browser: a wrong name fails the start at once.
        var targetPlaceholders = ReadTargetPlaceholders(settings, options.TargetPlaceholders);

        var environment = options.Environment ?? RunEnvironment.Current;
        var values = RunNameValues.For(settings, runId, TimeZoneInfo.ConvertTime(startedAt, timeProvider.LocalTimeZone), environment);
        var providerContext = new BrowserProviderContext(settings, values)
        {
            // The check's scope is one more test of the provider, so a session per class closes once it is done.
            PlannedTests = options.TargetCheck is null ? options.PlannedTests : [.. options.PlannedTests, TargetCheckContext.Test],
            Logger = logger,
            TimeProvider = timeProvider,
        };

        var createProvider = options.BrowserProviderFactory ?? BrowserProviderFactory.CreateAsync;
        var browserProvider = await CreateBrowserProviderAsync(settings, options.BrowserProviderStart, providerContext, createProvider, logger, cancellationToken);

        IReadOnlyList<ITestRunReporter> reporters = [];
        ReportingDispatcher? reporting = null;
        var reportingStarted = false;
        try
        {
            var contextOptions = new ContextOptionsFactory(settings, browserProvider.Devices);

            // Process-wide in Playwright: a second session of the same process at the same time would overwrite it.
            Assertions.SetDefaultExpectTimeout(settings.Execution.ExpectTimeoutMs);

            var run = CreateRun(settings, runId, seed, startedAt, environment, values, browserProvider, contextOptions, options.TestEngine);
            var (recordingStore, services) = CreateServices(settings, options, fileSystem, logger);
            reporters = await ReporterSelection.CreateAsync(settings, options.TestManagementProviders, services, run, logger);

            var dispatcherOptions = ReportingDispatcherOptions.FromSettings(settings.Reporting);
            dispatcherOptions.ResultsFilePath = fileSystem.Path.Combine(runDirectory, ResultsFile.FileName);
            dispatcherOptions.FileSystem = fileSystem;
            dispatcherOptions.TimeProvider = timeProvider;

            reporting = new ReportingDispatcher(reporters, dispatcherOptions, logger);
            var session = new AutomationSession(
                settings, runId, seed, startedAt, runDirectory, run, browserProvider, contextOptions, signInFlow, users, reporting, fileSystem, timeProvider, logger);
            session.RecordingStore = recordingStore;
            session.TargetPlaceholders = targetPlaceholders;
            session.LogStart();
            if (settings.Recording.Enabled)
            {
                session.CaseSteps = TestCaseStepCatalog.Create(settings, options.TestManagementProviders, services, logger);
                if (!string.IsNullOrWhiteSpace(settings.Recording.Tests))
                {
                    session.RecordingSelection = RecordingSelection.Read(fileSystem, settings.ResolvePath(settings.Recording.Tests));
                }

                if (settings.Recording.Publish)
                {
                    session.RecordingPublishers = RecordingPublisherFactory.Create(settings, options.TestManagementProviders, services, logger);
                }

                if (settings.Recording.Review.Enabled)
                {
                    var choice = RecordingReviewerFactory.Create(settings, options.RecordingReviewerProviders, services, logger);
                    session.ReviewsRecordings = true;
                    session.RecordingReviewer = choice.Reviewer;
                    session.ReviewerUnavailable = choice.Reason;
                }
            }

            if (options.TargetCheck is { } check)
            {
                await session.CheckTargetAsync(check, options.TargetCheckUsesBrowser, cancellationToken);
            }

            reportingStarted = true;
            await reporting.StartAsync(run, options.PlannedTests, cancellationToken);
            return session;
        }
        catch
        {
            await AbandonReportingAsync(reportingStarted ? reporting : null, reporters, logger);
            await browserProvider.DisposeAsync();
            throw;
        }
    }

    // Sends Reporting:ReplayFile through the reporters instead of running tests; needs no target and no browser.
    public static async Task<ReplayResult> ReplayAsync(
        UiAutomationSettings settings,
        AutomationSessionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.IsReplay)
        {
            throw new InvalidOperationException("Reporting:ReplayFile is not set.");
        }

        options ??= new AutomationSessionOptions();
        var logger = options.Logger ?? NullLogger.Instance;
        var fileSystem = options.FileSystem ?? new FileSystem();
        var path = settings.ResolvePath(settings.Reporting.ReplayFile!);

        ResultsFileContent content;
        try
        {
            content = ResultsFile.Read(fileSystem, path);
        }
        catch (FileNotFoundException exception)
        {
            throw new UiAutomationSettingsException($"Reporting:ReplayFile {path} does not exist.", exception);
        }

        if (content.Run is null)
        {
            throw new UiAutomationSettingsException($"Reporting:ReplayFile {path} has no run line; it is not a results file of this runtime.");
        }

        var (_, services) = CreateServices(settings, options, fileSystem, logger);
        var reporters = await ReporterSelection.CreateAsync(settings, options.TestManagementProviders, services, content.Run, logger);
        var dispatcherOptions = ReportingDispatcherOptions.FromSettings(settings.Reporting);
        dispatcherOptions.FileSystem = fileSystem;
        dispatcherOptions.TimeProvider = options.TimeProvider;

        await using var reporting = new ReportingDispatcher(reporters, dispatcherOptions, logger);
        foreach (var warning in content.Warnings)
        {
            reporting.AddWarning(warning);
        }

        logger.LogInformation("Replaying {Count} result(s) of run {RunId} from {Path}.", content.Results.Count, content.Run.RunId, path);
        await reporting.StartAsync(content.Run, content.PlannedTests, cancellationToken);
        foreach (var result in content.Results)
        {
            reporting.Report(result);
        }

        var summary = await reporting.CompleteAsync(cancellationToken: cancellationToken);
        LogRunUrls(logger, reporting);
        return new ReplayResult(summary, reporting.RunUrls, content.Results.Count);
    }

    // yyyyMMdd-HHmmss of now and 4 random lower-case letters or digits.
    public static string NewRunId(DateTimeOffset now, Random? random = null)
    {
        random ??= Random.Shared;
        var suffix = string.Create(4, random, static (span, source) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                span[index] = RunIdCharacters[source.Next(RunIdCharacters.Length)];
            }
        });

        return $"{now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)}-{suffix}";
    }

    // The text with every secret of the settings (SettingsRedaction.SecretValues: the pool passwords, the BrowserStack
    // access key, the reporters' API keys) and every pool user's e-mail as ***, in each form a URL or a JSON document
    // may carry them. CreateReport applies it to the failure and the output of every report.
    public string Redact(string? text)
    {
        return redact(text);
    }

    // The data of one attempt of a test, from the session seed.
    public SeededData CreateData(TestIdentity test, int attempt = 1)
    {
        ArgumentNullException.ThrowIfNull(test);
        return new SeededData(Seed, test.Id, attempt);
    }

    public ArtifactCollector CreateArtifacts(TestIdentity test, int attempt = 1)
    {
        ArgumentNullException.ThrowIfNull(test);
        return new ArtifactCollector(FileSystem, RunDirectory, test, attempt);
    }

    // A report with the session's properties (provider, engine and device unless browser is false, seed) under the
    // given ones. A failure caused by a missing user or browser becomes Blocked; any other outcome than Passed carries
    // the exception as its failure, except that a skip keeps only its reason (the exception's message), without a type
    // or stack trace. The failure's message and stack trace and the output go through Redact: a Playwright call log
    // keeps what a fill typed. browser: false for a test that used no browser (TestScopeOptions.Browser false and no
    // TestScope.OpenBrowserAsync), whose report names no provider, engine or device.
    public TestResultReport CreateReport(
        TestIdentity test,
        TestOutcome outcome,
        DateTimeOffset startedAt,
        TimeSpan duration,
        int attempt,
        Exception? exception = null,
        string? output = null,
        IReadOnlyList<TestArtifact>? artifacts = null,
        IReadOnlyDictionary<string, string>? properties = null,
        bool browser = true)
    {
        ArgumentNullException.ThrowIfNull(test);

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (browser)
        {
            values[TestRunProperties.Provider] = Settings.Browser.Provider.ToString();
            values[TestRunProperties.Engine] = ContextOptions.Engine.ToString().ToLowerInvariant();
        }

        values[TestRunProperties.Seed] = Seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
        values[TestRunProperties.Attempt] = attempt.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (browser && ContextOptions.Device is { } device)
        {
            values[TestRunProperties.Device] = device;
        }

        foreach (var (key, value) in properties ?? new Dictionary<string, string>())
        {
            values[key] = value;
        }

        var refined = AutomationOutcomes.Refine(outcome, exception);
        var failure = (refined, exception) switch
        {
            (TestOutcome.Passed, _) or (_, null) => null,
            (TestOutcome.Skipped, _) => new TestFailure(Redact(exception.Message), null, null, null, null),
            _ => Redacted(TestFailure.FromException(exception)),
        };

        return new TestResultReport(
            test,
            refined,
            startedAt,
            duration < TimeSpan.Zero ? TimeSpan.Zero : duration,
            attempt,
            failure,
            string.IsNullOrEmpty(output) ? null : Redact(output),
            artifacts ?? [],
            values);
    }

    // Sets up what several tests share, in a scope of its own (fixture: its artifacts folder and the seed of its data) with
    // a leased user and without a page. The scope is neither recorded nor reported, and it ends before this returns, so no
    // lease is held while the tests run. limit bounds setUp, not the wait for the user (Users:LeaseTimeoutSeconds does):
    // setUp's token ends with cancellationToken or after limit on TimeProvider, and a set-up passes it on (one that ignores
    // it runs on). A cancellation of the run itself is thrown again as it is. Any other failure becomes a
    // SharedFixtureException with one message: the fixture (its key is fixture.MethodName), the target, the reason through
    // the scope's Redact (also what the set-up registered with AddSecret) and the names of the scope's files, which no test
    // owns, so they are not attached. The failure is its inner exception only when its text holds no secret.
    public async Task SetUpSharedAsync(
        TestIdentity fixture,
        UserRequirement user,
        TimeSpan limit,
        Func<TestScope, CancellationToken, Task> setUp,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(setUp);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limit, TimeSpan.Zero);

        var options = new TestScopeOptions { User = user, Browser = false, SignedIn = false, Record = false };
        var end = await RunUnreportedAsync(fixture, $"the shared fixture '{fixture.MethodName}'", options, setUp, limit, cancellationToken);
        if (end.Failure is not { } failure)
        {
            Logger.LogInformation("The shared fixture '{Key}' was set up in {Seconds:0.0} s with {User}.", fixture.MethodName, end.Report.Duration.TotalSeconds, end.User);
            return;
        }

        // SformRunner, for one, reports a cancelled run as a timeout of its own: the limit names the reason.
        var reason = end.TimedOut
            ? $"TimeoutException: the set-up did not end within {limit.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} s"
            : end.Reason;
        var target = end.Redact(WithoutUserInfo(Settings.Target.BaseUrl ?? string.Empty));
        var files = end.Report.Artifacts.Count > 0 ? $" Its {string.Join(", ", end.Report.Artifacts.Select(artifact => artifact.Name))} are in {end.Directory}." : string.Empty;
        var stop = reason is [.., '.' or '!' or '?'] ? string.Empty : ".";
        throw new SharedFixtureException(
            $"The shared fixture '{fixture.MethodName}' ({LastPartOf(fixture.ClassName)}) was not set up on {target}: {reason}{stop} Every test that reads it fails with this message, and a retry does not set it up again.{files}",
            AutomationOutcomes.IsBlocking(failure),
            end.Inner);
    }

    // The final report of a test (one per test and attempt that is not run again). Never throws for a reporter (see
    // ReportingDispatcher.Report) or the browser provider, which learns that the test is done.
    public void Report(TestResultReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        Reporting.Report(report);
        try
        {
            BrowserProvider.TestCompleted(report.Test);
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "The browser provider did not take the end of {Test}.", report.Test.DisplayName);
        }
    }

    // Once: drains and completes the reporters (with the settings' warnings first), then closes the browsers, also when
    // the reporting failed. The stop itself is bounded by Reporting:CompleteTimeoutSeconds, not by a caller's token:
    // cancellationToken only ends the wait of this caller, so one caller's cancellation cannot cut the stop short for
    // the others.
    public Task<TestRunSummary> StopAsync(CancellationToken cancellationToken = default)
    {
        Task<TestRunSummary> stop;
        lock (stopGate)
        {
            stop = stopping ??= StopCoreAsync();
        }

        return stop.WaitAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    private static TestRunDescriptor CreateRun(
        UiAutomationSettings settings,
        string runId,
        int seed,
        DateTimeOffset startedAt,
        RunEnvironment environment,
        RunNameValues values,
        IBrowserProvider browserProvider,
        ContextOptionsFactory contextOptions,
        string? testEngine)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [TestRunProperties.RunId] = runId,
            [TestRunProperties.Target] = WithoutUserInfo(settings.Target.BaseUrl!),
            [TestRunProperties.Provider] = settings.Browser.Provider.ToString(),
            [TestRunProperties.Engine] = contextOptions.Engine.ToString().ToLowerInvariant(),
            [TestRunProperties.Headless] = settings.Browser.Headless ? "true" : "false",
            [TestRunProperties.Seed] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [TestRunProperties.Machine] = environment.Machine,
            [TestRunProperties.PlaywrightVersion] = PlaywrightVersion,
        };

        foreach (var (key, value) in browserProvider.Properties)
        {
            properties[key] = value;
        }

        AddIfSet(properties, TestRunProperties.Profile, settings.Profile);
        AddIfSet(properties, TestRunProperties.Device, contextOptions.Device);
        AddIfSet(properties, TestRunProperties.Branch, environment.Branch);
        AddIfSet(properties, TestRunProperties.Sha, environment.Sha);
        AddIfSet(properties, TestRunProperties.BuildNumber, environment.BuildNumber);
        AddIfSet(properties, TestRunProperties.BuildUrl, environment.BuildUrl);
        AddIfSet(properties, TestRunProperties.TestEngine, testEngine);

        var name = RunNameFormatter.Format(settings.Reporting.RunName, values);
        var description = settings.Reporting.RunDescription is { } pattern
            ? RunNameFormatter.Format(pattern, values, collapseSpaces: false)
            : RunDescriptions.Table(properties);

        return new TestRunDescriptor(runId, name, description, startedAt, properties);
    }

    // The store of Recording:Store (null without it; settings that make no store fail the start), and the services every
    // provider gets: the consumer's, with the run's configuration, the store and the session's logger.
    private static (IRecordingStore? Store, IServiceProvider Services) CreateServices(UiAutomationSettings settings, AutomationSessionOptions options, IFileSystem fileSystem, ILogger logger)
    {
        var services = options.Services ?? EmptyServiceProvider.Instance;
        var store = RecordingStoreFactory.Create(settings, options.RecordingStoreProviders, services, logger, fileSystem);
        return (store, new ReporterServices(services, settings.Configuration, logger, store));
    }

    private static void AddIfSet(Dictionary<string, string> properties, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            properties[key] = value;
        }
    }

    // The setup's names of the target, checked: a placeholder name that is no fixed field of the run in input.json and no
    // name the scope registers itself; an empty value is left out.
    private static Dictionary<string, string> ReadTargetPlaceholders(UiAutomationSettings settings, Func<UiAutomationSettings, IReadOnlyDictionary<string, string>>? read)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (read?.Invoke(settings) is not { } given)
        {
            return names;
        }

        var errors = new List<string>();
        foreach (var (name, value) in given)
        {
            if (!PlaceholderMap.IsName(name))
            {
                errors.Add($"IUiAutomationSetup.TargetPlaceholders: '{name}' is no placeholder name: a letter, then letters, digits and '-', without the angle brackets.");
            }
            else if (InputModelFile.RunFields.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"IUiAutomationSetup.TargetPlaceholders: '{name}' is a field of the run in input.json already ({string.Join(", ", InputModelFile.RunFields)}).");
            }
            else if (TestScope.OwnPlaceholders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"IUiAutomationSetup.TargetPlaceholders: '{name}' is a placeholder every scope registers itself ({string.Join(", ", TestScope.OwnPlaceholders)}).");
            }
            else if (!string.IsNullOrEmpty(value))
            {
                names[name] = value;
            }
        }

        return errors.Count > 0 ? throw new UiAutomationSettingsException(errors, []) : names;
    }

    // The URL without user:password@, which never belongs in a report.
    private static string WithoutUserInfo(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.UserInfo.Length > 0
            ? new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri.ToString()
            : url;
    }

    // After a start that failed: completes the runs of started reporters (the dispatcher disposes them), or disposes
    // reporters that no dispatcher started. Never throws, so the start's own error is the one that surfaces.
    private static async Task AbandonReportingAsync(ReportingDispatcher? reporting, IReadOnlyList<ITestRunReporter> reporters, ILogger logger)
    {
        if (reporting is null)
        {
            await ReporterSelection.DisposeAsync(reporters);
            return;
        }

        try
        {
            await reporting.DisposeAsync();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The reporters of the failed start did not complete cleanly.");
        }
    }

    private static void LogRunUrls(ILogger logger, ReportingDispatcher reporting)
    {
        foreach (var (system, url) in reporting.RunUrls)
        {
            logger.LogInformation("{System} run: {Url}", system, url);
        }
    }

    private TestFailure Redacted(TestFailure failure)
    {
        return failure with
        {
            Message = Redact(failure.Message),
            StackTrace = failure.StackTrace is null ? null : Redact(failure.StackTrace),
        };
    }

    // The provider of the settings, started now (BrowserProviderStart.WithSession, or a session with Browser:Device,
    // whose descriptors come from Playwright's driver), or at the first lease a scope asks for.
    private static async Task<IBrowserProvider> CreateBrowserProviderAsync(
        UiAutomationSettings settings,
        BrowserProviderStart start,
        BrowserProviderContext context,
        Func<BrowserProviderContext, CancellationToken, Task<IBrowserProvider>> create,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (start == BrowserProviderStart.OnFirstLease)
        {
            if (string.IsNullOrWhiteSpace(settings.Browser.Device))
            {
                return new LazyBrowserProvider(settings, token => create(context, token), logger);
            }

            logger.LogInformation(
                "Browser:Device '{Device}' needs the device descriptors of Playwright's driver: the {Provider} browser provider starts with the session.",
                settings.Browser.Device,
                settings.Browser.Provider);
        }

        return await create(context, cancellationToken);
    }

    // The setup's check of the target, once, before any reporter creates a run: in a scope of its own
    // (TargetCheckContext.Test) with a leased user and, unless usesBrowser is false, a signed-in page, whose artifacts
    // follow the Execution policies and which is not reported (RunUnreportedAsync). Any exception of the check becomes a
    // TargetCheckException that names its artifacts; its message goes through the scope's Redact, and an exception whose
    // text holds a secret is not kept as its inner exception.
    private async Task CheckTargetAsync(Func<TargetCheckContext, CancellationToken, Task> check, bool usesBrowser, CancellationToken cancellationToken)
    {
        var end = await RunUnreportedAsync(
            TargetCheckContext.Test,
            "the target check",
            new TestScopeOptions { Browser = usesBrowser, Record = false },
            (scope, token) => check(new TargetCheckContext(scope), token),
            limit: null,
            cancellationToken);

        if (end.Failure is not null)
        {
            var artifacts = end.Report.Artifacts.Count > 0 ? $" The check's {string.Join(", ", end.Report.Artifacts.Select(artifact => artifact.Name))} are in {end.Directory}." : string.Empty;
            throw new TargetCheckException($"The target check failed: {end.Reason}{artifacts}", end.Inner);
        }

        Logger.LogInformation("The target check passed in {Seconds:0.0} s with {User}.", end.Report.Duration.TotalSeconds, end.User);
    }

    // The steps of a scope that is no test (the target check, the set-up of a shared fixture): it begins, which leases its
    // user, runs work, ends without a report, which returns the user, and tells the browser provider that it is done (what
    // names the scope in the warning when the provider throws: "the target check"). With a limit, work's token also ends
    // after it on TimeProvider. A cancellation of the run itself (cancellationToken) is thrown again as it is. Any other
    // failure is in the end: its reason ("<type>: <message>", the message alone for a TargetCheckException) through the
    // scope's Redact, which also knows what the work registered with AddSecret and still redacts after the end, and the
    // failure as the inner exception to keep only when that Redact leaves its text as it is.
    private async Task<UnreportedEnd> RunUnreportedAsync(
        TestIdentity test,
        string what,
        TestScopeOptions options,
        Func<TestScope, CancellationToken, Task> work,
        TimeSpan? limit,
        CancellationToken cancellationToken)
    {
        await using var scope = TestScope.Create(this, test, options);
        Exception? failure = null;
        var limitEnded = false;
        try
        {
            await scope.BeginAsync(cancellationToken);
            if (limit is { } bound)
            {
                using var limited = new CancellationTokenSource(bound, TimeProvider);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limited.Token);
                try
                {
                    await work(scope, linked.Token);
                }
                finally
                {
                    limitEnded = limited.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
                }
            }
            else
            {
                await work(scope, cancellationToken);
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        var cancelled = failure is OperationCanceledException && cancellationToken.IsCancellationRequested;
        var timedOut = failure is not null && limitEnded;
        var outcome = failure is null ? TestOutcome.Passed : cancelled ? TestOutcome.Cancelled : timedOut ? TestOutcome.Timeout : TestOutcome.Failed;
        var user = scope.HasUser ? scope.User.ToString() : "no user";
        var report = await scope.EndAsync(outcome, failure, report: false);
        try
        {
            BrowserProvider.TestCompleted(test);
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "The browser provider did not take the end of {What}.", what);
        }

        if (cancelled)
        {
            ExceptionDispatchInfo.Throw(failure!);
        }

        if (failure is null)
        {
            return new UnreportedEnd(report, scope.Artifacts.Directory, user, scope.Redact, null, null, null, false);
        }

        var reason = scope.Redact(failure is TargetCheckException ? failure.Message : $"{failure.GetType().Name}: {failure.Message}");
        var text = failure.ToString();
        return new UnreportedEnd(report, scope.Artifacts.Directory, user, scope.Redact, failure, reason, scope.Redact(text) == text ? failure : null, timedOut);
    }

    // "AnnotationQueriesFixture" of "_42.Platform.Cli.AutomationTests.Fixtures.AnnotationQueriesFixture".
    private static string LastPartOf(string className)
    {
        return className[(className.LastIndexOfAny(['.', '+']) + 1)..];
    }

    private void LogStart()
    {
        Logger.LogInformation(
            "UI automation run {RunId} '{RunName}': seed {Seed} (Execution:Seed repeats the data), Playwright {PlaywrightVersion}, artifacts in {RunDirectory}.",
            RunId,
            Run.Name,
            Seed,
            PlaywrightVersion,
            RunDirectory);
        Logger.LogInformation(
            "UI automation settings from {Sources}:{NewLine}{Settings}",
            string.Join(", ", Settings.Sources),
            Environment.NewLine,
            Settings.Describe());

        foreach (var warning in Settings.Warnings.Concat(ContextOptions.Warnings))
        {
            Logger.LogWarning("{Warning}", warning);
        }
    }

    private async Task<TestRunSummary> StopCoreAsync()
    {
        TestRunSummary summary;
        try
        {
            summary = await Reporting.CompleteAsync([.. Settings.Warnings, .. ContextOptions.Warnings], CancellationToken.None);
        }
        finally
        {
            try
            {
                await BrowserProvider.DisposeAsync();
            }
            catch (Exception exception)
            {
                Logger.LogWarning(exception, "The browser provider did not close cleanly.");
            }
        }

        Logger.LogInformation(
            "UI automation run {RunId}: {Passed} passed, {Failed} failed, {Skipped} skipped, {Blocked} blocked, {Warnings} warning(s).",
            RunId,
            summary.Passed,
            summary.Failed,
            summary.Skipped,
            summary.Blocked,
            summary.Warnings.Count);
        LogRunUrls(Logger, Reporting);
        return summary;
    }

    private static string ReviewLine(TestIdentity test, RecordingReviewFile review, CaseReview reviewed)
    {
        var line = new
        {
            test = RecordingSelection.NameOf(test),
            variant = test.Variant,
            system = reviewed.System,
            @case = reviewed.Id,
            verdict = reviewed.Verdict,
            counts = reviewed.Counts,
            summary = reviewed.Summary,
            gaps = reviewed.Steps
                .Where(step => StepVerdicts.IsGap(step.Verdict))
                .Select(step => new { step = step.Number, verdict = step.Verdict, gaps = step.Gaps.Count > 0 ? step.Gaps : step.Checks }),
            reviewer = reviewed.Model ?? review.Reviewer?.Model,
            error = reviewed.Error,
        };
        return System.Text.Json.JsonSerializer.Serialize(line, LogJsonOptions);
    }

    // How a scope of RunUnreportedAsync ended: its unsent report, its artifacts folder, its user, its Redact, and for a
    // failure the failure, its redacted reason, the inner exception to keep (null when its text holds a secret) and whether
    // the limit ended the work.
    private sealed record UnreportedEnd(
        TestResultReport Report,
        string Directory,
        string User,
        Func<string?, string> Redact,
        Exception? Failure,
        string? Reason,
        Exception? Inner,
        bool TimedOut);
}
