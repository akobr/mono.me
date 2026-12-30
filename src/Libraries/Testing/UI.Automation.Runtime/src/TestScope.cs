using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Artifacts;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Http;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Recording.Review;
using _42.Testing.UI.Automation.Runtime.Recording.Terminal;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime;

// What one attempt of one test gets, and everything the engine hooks only delegate to. Create never touches the
// browser; BeginAsync leases the user, acquires the browser, creates the context (signed in from the cached storage
// state), starts tracing, captures the console, page errors and failed requests, and opens the page. EndAsync always
// works, also after a BeginAsync that threw: it keeps the screenshot, trace and video per the Execution policies,
// hands the refreshed sign-in of every signed-in context back to the cache (or drops it when the context shows the
// user signed out), writes console.log, closes the contexts, releases the browser, returns the users and hands the
// report to the dispatcher. It never throws; a cleanup step that fails is logged.
//
// A scope without a browser (TestScopeOptions.Browser false) leases the user and has its data and artifacts, but
// acquires no browser in BeginAsync: Browser, Context and Page throw, no screenshot, trace or video is taken, and its
// artifacts are what the test attaches (AttachTextAsync, Artifacts). OpenBrowserAsync acquires a browser on demand, in
// any scope, and returns a new context of it (signed in as a user when asked); the scope closes it and releases the
// browser at its end. Its console goes to console.log; it is not traced.
//
// What the scope writes (AttachTextAsync, console.log) and its report go through Redact: the session's (the settings'
// secrets, the pool e-mails) and the secrets the test registered with AddSecret, e.g. a credential a command printed.
//
// The cached sign-in is never redone on the test's page: that page is traced, and a trace keeps the parameters of
// every action, the typed password included. A test that signs in itself (TestScopeOptions.SignedIn false) has that
// exposure in its trace.zip; turn its trace off (Execution:Trace Off) when it types a real password.
//
// Every URL in console.log also loses its query and fragment (as ?*** or #***): the URLs of a sign-in carry its code,
// state or tokens.
//
// The test's steps (StepAsync) are tracing groups, so the trace viewer shows them, and the step that was running names
// the failure in the report ("Step 4 · Click Create: …"). In recording mode (Recording:Enabled) BeginAsync always
// traces (without the trace's screenshots, whose screencast would shrink the video) and then starts the page's
// screencast: recording.webm, with the cursor and action labels (not for a test that signs in itself) and a chapter card
// per step with the case step's expected result. EndAsync holds the last frame, stops the screencast and builds the
// timeline from the trace: timeline.json, recording.vtt, chapters.vtt and recording.srt. trace.zip stays only per
// Execution:Trace.
//
// The input and output models (Output): Placeholders names the values of the attempt (the scope registers <run>,
// <base-url>, the names of the target and <user>), Output keeps what the product answered per step, with the snapshot of
// the page at the end of each step (Output:AriaSnapshots) and the calls of the clients of CreateHttpClient.
// CompleteStepsAsync ends the last step before the test's clean-up; EndAsync writes input.json and output.json of a scope
// that is recorded (TestScopeOptions.Record), always in recording mode and else as Output:Keep says.
public sealed partial class TestScope : IAsyncDisposable
{
    public const string RecordingFileName = "recording.webm";

    // The asciicast of a terminal recording (Terminal).
    public const string CastFileName = "recording.cast";

    // The whole record of a terminal recording: commands, input, output with real times, verifications (TerminalLog).
    public const string LogFileName = "recording.log";

    // The longest sentence of a check (VerifyAsync) that a trace and a recording keep.
    public const int MaxSentenceLength = 1_000;

    // The placeholders every scope registers itself: the run's id, the target's address and the leased user.
    internal static readonly IReadOnlyList<string> OwnPlaceholders = ["run", "base-url", "user"];

    private readonly TestScopeOptions options;
    private readonly ConcurrentQueue<string> consoleLines = new();
    private readonly ConcurrentDictionary<string, string> properties = new(StringComparer.Ordinal);
    private readonly List<TestUser> extraUsers = [];
    private readonly List<IBrowserContext> extraContexts = [];
    private readonly List<(IBrowserContext Context, TestUser User)> signedInContexts = [];
    private readonly List<string> secrets = [];
    private readonly List<RecordedStep> steps = [];
    private readonly List<HttpClient> clients = [];
    private readonly object gate = new();

    // Held while OpenBrowserAsync acquires the browser on demand and while ReleaseAsync releases it.
    private readonly SemaphoreSlim browserGate = new(1, 1);
    private TestUser? user;
    private volatile BrowserLease? lease;
    private IBrowserContext? context;
    private IPage? page;
    private string? videoDirectory;
    private bool tracing;
    private bool stepOpen;
    private int openChecks;
    private bool clientsDisposed;
    private ScopeRecorder? recorder;
    private TerminalRecorder? terminal;
    private RecordingTimeline? writtenTimeline;
    private int begun;
    private int started;
    private int contextsClosed;
    private int released;
    private Task<TestResultReport>? ending;
    private Task? completing;

    // The secrets of AddSecret; null until the first one.
    private volatile SecretRedactor? secretRedactor;

    private TestScope(AutomationSession session, TestIdentity test, TestScopeOptions options)
    {
        this.options = options;
        Session = session;
        Test = test;
        Attempt = options.Attempt;
        StartedAt = options.StartedAt ?? session.TimeProvider.GetUtcNow();
        Data = session.CreateData(test, options.Attempt);
        Artifacts = session.CreateArtifacts(test, options.Attempt);
        Placeholders = new PlaceholderMap(Warn, options.Variant?.Location);
        Output = new OutputModel(session.Settings.Output, options.Record, session.TimeProvider, Warn);
        RegisterOwnPlaceholders();
    }

    // What BeginAsync was doing when a budget of the engine ran out.
    private enum BeginStep
    {
        Lease,
        Browser,
        SignIn,
        Page,
    }

    public AutomationSession Session { get; }

    public TestIdentity Test { get; }

    public int Attempt { get; }

    public DateTimeOffset StartedAt { get; }

    public SeededData Data { get; }

    public ArtifactCollector Artifacts { get; }

    // The placeholders of the attempt: what Fill puts into the test's model and texts, and what Normalize puts back into
    // the output model. They work also with Output:Enabled off.
    public PlaceholderMap Placeholders { get; }

    // The output model of the attempt, written as output.json at the end.
    public OutputModel Output { get; }

    // What BeginAsync threw; EndAsync reports it when the engine passes no exception of its own.
    public Exception? BeginException { get; private set; }

    // Whether BeginAsync finished: the user is leased and, with a browser, the context and the page are open.
    public bool IsStarted => Volatile.Read(ref started) != 0;

    // Whether BeginAsync opens a browser context and a page (TestScopeOptions.Browser).
    public bool UsesBrowser => options.Browser;

    // The browser of the test: BeginAsync's, or OpenBrowserAsync's in a scope without a browser.
    public BrowserLease Browser => lease ?? throw (options.Browser ? NotStarted() : NoBrowser("browser", "OpenBrowserAsync was not called"));

    public IBrowserContext Context => context ?? throw (options.Browser ? NotStarted() : NoBrowser("context", "OpenBrowserAsync opens one"));

    public IPage Page => page ?? throw (options.Browser ? NotStarted() : NoBrowser("page", "OpenBrowserAsync opens a context, whose NewPageAsync opens one"));

    public bool HasUser => user is not null;

    public TestUser User => user ?? throw new InvalidOperationException("The test leased no user (TestScopeOptions.LeaseUser is false).");

    // The users of LeaseAnotherUserAsync; returned at the end.
    public IReadOnlyList<TestUser> ExtraUsers
    {
        get
        {
            lock (gate)
            {
                return extraUsers.ToArray();
            }
        }
    }

    // Added to the report's properties, e.g. the keys the test created.
    public IDictionary<string, string> Properties => properties;

    // The steps the test started (StepAsync), in order.
    public IReadOnlyList<RecordedStep> Steps
    {
        get
        {
            lock (gate)
            {
                return steps.ToArray();
            }
        }
    }

    // Whether the test is being recorded (Recording:Enabled, after BeginAsync): its page, or its terminal (Terminal).
    public bool IsRecording => recorder?.IsRecording == true || terminal is not null;

    // In recording mode, the terminal of a scope without a browser: the test's tool reports each run of a command
    // (TerminalRecorder.Run) and each check (Verification) to it; at the end the scope composes them into recording.cast,
    // renders recording.webm in the session's browser and writes the timeline and captions, as for a page. Null without
    // Recording:Enabled, in a scope with a browser, and for a scope that is not recorded (TestScopeOptions.Record).
    public TerminalRecorder? Terminal => terminal;

    public static TestScope Create(AutomationSession session, TestIdentity test, TestScopeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(test);

        options ??= new TestScopeOptions();
        if (options.Browser && options.SignedIn && !options.LeaseUser)
        {
            throw new ArgumentException("TestScopeOptions.SignedIn needs LeaseUser.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(options.Attempt, 1, nameof(options));
        return new TestScope(session, test, options);
    }

    // Once per scope. On failure the exception is kept in BeginException and rethrown; call EndAsync anyway. A
    // cancellation of cancellationToken while TestScopeOptions.TestCancellation is not cancelled is a budget of the
    // engine that ran out; it becomes the exception of the step that did not finish (see TestScopeOptions).
    public async Task BeginAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref begun, 1) != 0)
        {
            throw new InvalidOperationException("BeginAsync runs once per scope.");
        }

        var step = BeginStep.Lease;
        try
        {
            if (options.LeaseUser)
            {
                user = await Session.Users.LeaseAsync(options.User, cancellationToken);
                if (user.DisplayName is { Length: > 0 } displayName)
                {
                    Placeholders.Set("user", displayName);
                }
            }

            if (options.Browser)
            {
                step = BeginStep.Browser;
                lease = await Session.BrowserProvider.AcquireAsync(Test, cancellationToken);

                step = BeginStep.SignIn;
                string? storageState = null;
                if (options.SignedIn && Session.StorageStates is { } cache)
                {
                    storageState = await cache.GetAsync(user!, lease.Browser, Session.ContextOptions.Create(), Artifacts, cancellationToken);
                }

                step = BeginStep.Page;

                var execution = Session.Settings.Execution;
                var recording = Session.Settings.Recording.Enabled && options.Record;
                if (execution.Video != ArtifactPolicy.Off && !recording)
                {
                    videoDirectory = Artifacts.GetPath(".video");
                }

                context = await NewContextCoreAsync(storageState, videoDirectory, label: null);
                if (storageState is not null)
                {
                    lock (gate)
                    {
                        signedInContexts.Add((context, user!));
                    }
                }

                // A recording reads its timeline from the trace, which must not take screenshots: their screencast would
                // be the one the video gets (800×500 frames in a grey picture).
                if (execution.Trace != ArtifactPolicy.Off || recording)
                {
                    await context.Tracing.StartAsync(new TracingStartOptions
                    {
                        Title = Test.DisplayName,
                        Screenshots = !recording,
                        Snapshots = true,
                    });
                    tracing = true;
                }

                page = await context.NewPageAsync();
                if (recording)
                {
                    // A test that signs in itself types a password, which an action label would show.
                    var signsInItself = options.LeaseUser && !options.SignedIn && Session.SignInFlow is not null;
                    var started = new ScopeRecorder(Session.Settings.Recording, Session.TimeProvider, showActions: !signsInItself);
                    await started.StartAsync(page, Artifacts.GetPath(RecordingFileName));
                    recorder = started;
                }
            }
            else if (Session.Settings.Recording.Enabled && options.Record)
            {
                terminal = new TerminalRecorder();
            }

            Volatile.Write(ref started, 1);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested && options.TestCancellation is { IsCancellationRequested: false })
        {
            BeginException = OutOfTime(step, exception);
            throw BeginException;
        }
        catch (Exception exception)
        {
            BeginException = exception;
            throw;
        }
    }

    // Starts the next step of the test and ends the one before: a tracing group named "Step <n> · <title>" (n is caseStep,
    // the number of the step in the linked case, or the step's own number), and in recording mode the step's chapter card
    // with the case step's expected result (when the session reads the case's steps), after a hold that keeps the last
    // captions of the step before over it. A step lasts until the next one or the end of the test. Steps are flat: call
    // it at the start of each step of the case. A test without a page records its steps for the report only.
    public async Task StepAsync(string title, int? caseStep = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (caseStep is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(caseStep), caseStep, "The steps of a case are numbered from 1.");
        }

        if (!IsStarted)
        {
            throw NotStarted();
        }

        // The end of the step before: the snapshot of its page, in the trace's group of that step.
        if (page is { } ending)
        {
            await Output.ObservePageAsync(ending);
        }

        string? expected = null;
        if (IsRecording && caseStep is { } number && Session.CaseSteps is { } catalog)
        {
            expected = (await catalog.FindAsync(Test, number, cancellationToken))?.ExpectedResult;
        }

        RecordedStep step;
        lock (gate)
        {
            step = new RecordedStep(steps.Count + 1, caseStep, title.Trim(), expected);
            steps.Add(step);
            Output.Step(step);
        }

        if (tracing && context is { } traced)
        {
            if (stepOpen)
            {
                if (recorder is { } holding)
                {
                    await holding.HoldStepAsync(cancellationToken);
                }

                await traced.Tracing.GroupEndAsync();
            }

            await traced.Tracing.GroupAsync(step.Label);
            stepOpen = true;
        }

        if (recorder is { } current)
        {
            // The card is part of the video: the secrets of the scope are hidden in it, as in the report and the timeline.
            await current.ShowChapterAsync(Redact(step.Label), expected is null ? null : Redact(expected));
        }

        terminal?.Step(step);
    }

    // The sentence the recording shows for the next verification of the test instead of the generated one, e.g. "no toast
    // is shown" before Expect(toasts).ToHaveCountAsync(0). A marker in the trace (a tracing group "Because: …"); nothing
    // without a trace.
    public async Task BecauseAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        cancellationToken.ThrowIfCancellationRequested();

        if (tracing && context is { } traced)
        {
            await traced.Tracing.GroupAsync(TimelineBuilder.BecauseMarker + text.Trim());
            await traced.Tracing.GroupEndAsync();
        }
    }

    // Runs a check that is no assertion of Playwright (a downloaded file, a recorded request, what the browser keeps) and
    // shows it in the recording as a verification with the sentence, which says what holds: "the file is named
    // \"acme.env\"". In the trace it is a tracing group around the check ("Verify: …"), with a group "Failed: …" in it when
    // the check throws; in a terminal recording it is a caption. The check's exception goes on as it is. The sentence may
    // hold a whole text (a copied one, a document): it is written on one line, its end left out after MaxSentenceLength,
    // and redacted before that, so register a secret (AddSecret) before a sentence can hold it. The check never starts a
    // step.
    public async Task VerifyAsync(string sentence, Func<Task> check)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sentence);
        ArgumentNullException.ThrowIfNull(check);

        var shown = ShownSentence(sentence);
        var traced = tracing ? context : null;
        if (traced is not null)
        {
            await traced.Tracing.GroupAsync(TimelineBuilder.VerifyMarker + shown);
            Interlocked.Increment(ref openChecks);
        }

        try
        {
            await check();
        }
        catch (Exception exception)
        {
            var reason = RedactFailure(FirstLine(exception));
            terminal?.Verification(shown, false, reason);
            if (traced is not null)
            {
                Interlocked.Decrement(ref openChecks);
                await EndFailedVerificationAsync(traced, reason);
            }

            throw;
        }

        terminal?.Verification(shown, true);
        if (traced is not null)
        {
            Interlocked.Decrement(ref openChecks);
            await traced.Tracing.GroupEndAsync();
        }
    }

    // Hides the action labels of a recording until the returned handle is disposed, around an action that types a secret
    // (a label shows what a fill typed); nothing outside recording mode. The trace still holds the value; the timeline
    // masks it through Redact (AddSecret) or when the field is a password.
    public Task<IAsyncDisposable> HideActionsAsync()
    {
        return recorder is { } current ? current.HideActionsAsync() : Task.FromResult<IAsyncDisposable>(ScopeRecorder.NoAction.Instance);
    }

    // A second user for the test (e.g. one who accepts an invitation); returned at the end. Its display name, when the
    // pool gives one, is <user-n> of the placeholders.
    public async Task<TestUser> LeaseAnotherUserAsync(UserRequirement requirement, CancellationToken cancellationToken = default)
    {
        var other = await Session.Users.LeaseAsync(requirement, cancellationToken);
        lock (gate)
        {
            extraUsers.Add(other);
        }

        if (other.DisplayName is { Length: > 0 } displayName)
        {
            Placeholders.Next("user", displayName);
        }

        return other;
    }

    // Ends the last step for the output model: the snapshot of the page as the test left it. After it, nothing is observed
    // any more. The engine adapter calls it before the test's clean-up, and EndAsync calls it for a scope without one. Once:
    // later calls return the same task. Never throws.
    public Task CompleteStepsAsync()
    {
        lock (gate)
        {
            return completing ??= CompleteStepsCoreAsync();
        }
    }

    // A browser context for a test that needs one now, e.g. one without a browser that approves a device code on a web
    // page: acquires the scope's browser on demand (once; a scope with a browser keeps the one of BeginAsync) and returns
    // a new context of it, signed in as asUser when given (and a sign-in flow is set; the user's cached sign-in, as for
    // a test's page). Call it after BeginAsync, as often as needed; the scope closes every context, hands their sign-ins
    // back to the cache and releases the browser at its end. Its console goes to console.log; it is not traced. A
    // browser that is not available throws (e.g. BrowserUnavailableException).
    public async Task<IBrowserContext> OpenBrowserAsync(TestUser? asUser = null, CancellationToken cancellationToken = default)
    {
        if (!IsStarted)
        {
            throw NotStarted();
        }

        if (lease is null)
        {
            await AcquireBrowserAsync(cancellationToken);
        }

        return await NewContextAsync(asUser, cancellationToken);
    }

    // An HTTP client of the attempt for calls the test makes itself, such as a read of the API. Each call becomes an
    // observation of the output model (kind http, or mcp for a call of an MCP server). It follows no redirect and keeps no
    // cookies, so the test sees the server's own answer. The scope disposes it at its end.
    //
    // baseAddress: an absolute http or https URL; a missing / at its end is added, so that v1/auth/configuration
    // resolves below …/api. Call it after BeginAsync and before EndAsync. Nothing is observed with Output:Enabled off, in
    // a scope that is not recorded and after the last step (CompleteStepsAsync), so not in the test's clean-up; the
    // client works in all three cases. It takes only asynchronous calls: Send throws NotSupportedException, because a
    // synchronous call would not be observed. See ObservingHttpHandler for what an observation keeps.
    public HttpClient CreateHttpClient(Uri baseAddress)
    {
        return AddClient(ClientAddress(baseAddress), () => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
    }

    // Writes a text file of the test (e.g. the output of a command it ran) to its artifacts, through Redact: the
    // settings' secrets, the pool users' e-mails and the secrets of AddSecret become ***. The report lists it, and the
    // engine adapter attaches it to the test's result. A file the test wrote itself is listed with Artifacts.Add as it
    // is (mask its text with Redact first when it may hold a secret).
    public Task<TestArtifact> AttachTextAsync(string fileName, string content, ArtifactKind kind = ArtifactKind.Output, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(content);
        if (string.Equals(fileName, InputModelFile.FileName, StringComparison.OrdinalIgnoreCase) || string.Equals(fileName, OutputModelFile.FileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"The scope writes {fileName} itself (the input and output models); attach the text under another name.", nameof(fileName));
        }

        return Artifacts.WriteTextAsync(fileName, Redact(content), kind, cancellationToken);
    }

    // A secret the test came by at run time, which the settings do not know: the API key or client secret of a machine
    // it created, a token a command printed. From then on AttachTextAsync and Redact show it as ***, in every form the
    // session's Redact knows (as is, trimmed, URL-encoded, JSON-escaped); console.log and the failure and output of the
    // scope's report hide it also when it was registered after it appeared. A file written before is not rewritten, so
    // register a secret before attaching a text that holds it. A value shorter than 4 characters is ignored, as for the
    // settings' secrets (masking it would mask ordinary text everywhere).
    public void AddSecret(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        lock (gate)
        {
            secrets.Add(value);
            secretRedactor = new SecretRedactor(secrets);
        }
    }

    // The text as the scope's artifacts and report show it: the session's Redact (the settings' secrets and the pool
    // users' e-mails), then the secrets of AddSecret.
    public string Redact(string? text)
    {
        return WithoutScopeSecrets(Session.Redact(text));
    }

    // The text of a failure as a report shows it: Redact, and also what is left of a secret of AddSecret that the message
    // cut (at least 12 characters of it): an assertion can show only the part of a text around the first difference.
    public string RedactFailure(string? text)
    {
        var redacted = Session.Redact(text);
        return secretRedactor is { } scoped ? scoped.RedactParts(redacted) : redacted;
    }

    // Another context of the test's browser, signed in as asUser when given (and a sign-in flow is set); closed at the end.
    // Its console goes to the same console.log; it is not traced. In a scope without a browser, after OpenBrowserAsync.
    public async Task<IBrowserContext> NewContextAsync(TestUser? asUser = null, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref contextsClosed) != 0)
        {
            throw Ended();
        }

        var browserLease = Browser;
        string? storageState = null;
        if (asUser is not null && Session.StorageStates is { } cache)
        {
            storageState = await cache.GetAsync(asUser, browserLease.Browser, Session.ContextOptions.Create(), Artifacts, cancellationToken);
        }

        int number;
        lock (gate)
        {
            number = extraContexts.Count + 2;
        }

        var created = await NewContextCoreAsync(storageState, null, asUser?.Fingerprint ?? $"context-{number}");

        // The scope may have ended while the context opened (e.g. the engine's timeout ended the test inside
        // OpenBrowserAsync). CloseContextsAsync sets its flag and takes its list under the same lock, so the context is
        // either on that list or closed here.
        bool ended;
        lock (gate)
        {
            ended = contextsClosed != 0;
            if (!ended)
            {
                extraContexts.Add(created);
                if (storageState is not null)
                {
                    signedInContexts.Add((created, asUser!));
                }
            }
        }

        if (ended)
        {
            await TryAsync("closing a context opened after the end", () => created.CloseAsync());
            throw Ended();
        }

        return created;
    }

    // Once; later calls return the same report. outcome: the engine's verdict (a failure from a missing user or browser
    // becomes Blocked); exception: what failed the test, BeginException when null; output: the test's captured output;
    // report: false for an attempt the engine runs again, whose report only goes back to the caller (the artifacts stay).
    public Task<TestResultReport> EndAsync(TestOutcome outcome, Exception? exception = null, string? output = null, bool report = true)
    {
        lock (gate)
        {
            return ending ??= EndCoreAsync(outcome, exception ?? BeginException, output, report);
        }
    }

    // Cleans up without a report when EndAsync was not called.
    public async ValueTask DisposeAsync()
    {
        Task<TestResultReport>? current;
        lock (gate)
        {
            current = ending;
        }

        if (current is not null)
        {
            await current;
            return;
        }

        await CloseContextsAsync();
        await ReleaseAsync(null);
    }

    // Every http(s) URL of the text without its query and fragment, which may carry the codes and tokens of a sign-in.
    internal static string WithoutUrlQueries(string text)
    {
        return UrlQueryPattern().Replace(text, match => $"{match.Groups["url"].Value}{match.Groups["rest"].Value[0]}{SettingsRedaction.Mask}");
    }

    // For the unit tests: the same over another inner handler.
    internal HttpClient CreateHttpClient(Uri baseAddress, HttpMessageHandler inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return AddClient(ClientAddress(baseAddress), () => inner);
    }

    private static bool Keeps(ArtifactPolicy policy, bool failed)
    {
        return policy == ArtifactPolicy.Always || (policy == ArtifactPolicy.OnFailure && failed);
    }

    private static InvalidOperationException NotStarted()
    {
        return new InvalidOperationException("The test scope has not begun (BeginAsync) or its start failed.");
    }

    private static InvalidOperationException NoBrowser(string what, string hint)
    {
        return new InvalidOperationException($"The test scope has no {what}: it runs without a browser (TestScopeOptions.Browser is false); {hint}.");
    }

    private static InvalidOperationException Ended(string what = "opens no more browser contexts")
    {
        return new InvalidOperationException($"The test scope has ended (EndAsync); it {what}.");
    }

    [GeneratedRegex(@"(?<url>\bhttps?://[^\s?#""'<>]+)(?<rest>[?#][^\s""'<>]*?)(?=[:,.;)]?(?:[\s""'<>]|$))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UrlQueryPattern();

    private Exception OutOfTime(BeginStep step, OperationCanceledException exception)
    {
        const string budget = "the engine's time for the start of the test ran out (e.g. its hook timeout)";
        return step switch
        {
            BeginStep.Lease => new UserLeaseException($"No user with {options.User} was leased before {budget}; the pool has {Session.Users.Users.Count}, {Session.Users.LeasedCount} leased."),
            BeginStep.Browser => new BrowserUnavailableException($"No {Session.BrowserProvider.Kind} browser was available before {budget}.", exception),
            BeginStep.SignIn => new TimeoutException($"The sign-in of {user} did not finish before {budget}.", exception),
            _ => new TimeoutException($"The context and page of the test did not open before {budget}.", exception),
        };
    }

    // OpenBrowserAsync's browser, once; under the browser gate, so a release at the end either sees it or prevents it.
    private async Task AcquireBrowserAsync(CancellationToken cancellationToken)
    {
        await browserGate.WaitAsync(cancellationToken);
        try
        {
            if (Volatile.Read(ref released) != 0)
            {
                throw Ended();
            }

            lease ??= await Session.BrowserProvider.AcquireAsync(Test, cancellationToken);
        }
        finally
        {
            browserGate.Release();
        }
    }

    // The base address of a client, with a / at its end; checked before the scope's state, so a wrong address is named
    // in every state.
    private Uri ClientAddress(Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri || (baseAddress.Scheme != Uri.UriSchemeHttp && baseAddress.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"The base address '{Redact(baseAddress.OriginalString)}' of an HTTP client is not an absolute http or https URL, e.g. http://127.0.0.1:7071/api.", nameof(baseAddress));
        }

        return baseAddress.AbsolutePath.EndsWith('/') ? baseAddress : new Uri(baseAddress, baseAddress.AbsolutePath + "/");
    }

    // A client of the attempt over the inner handler, kept for ReleaseAsync. The list and the flag under one lock: a client
    // made while the scope ends is either on the list or disposed here.
    private HttpClient AddClient(Uri address, Func<HttpMessageHandler> inner)
    {
        if (!IsStarted)
        {
            throw NotStarted();
        }

        var client = new HttpClient(new ObservingHttpHandler(Output, address, inner())) { BaseAddress = address };
        lock (gate)
        {
            if (!clientsDisposed && ending is null)
            {
                clients.Add(client);
                return client;
            }
        }

        client.Dispose();
        throw Ended("makes no more HTTP clients");
    }

    private async Task<IBrowserContext> NewContextCoreAsync(string? storageState, string? recordVideoDirectory, string? label)
    {
        var execution = Session.Settings.Execution;
        var created = await Browser.Browser.NewContextAsync(Session.ContextOptions.Create(storageState, recordVideoDirectory));
        created.SetDefaultTimeout(execution.ActionTimeoutMs);
        created.SetDefaultNavigationTimeout(execution.NavigationTimeoutMs);

        var prefix = label is null ? string.Empty : $"[{label}] ";
        created.Console += (_, message) => Log($"{prefix}[{message.Type}] {message.Text}{(string.IsNullOrEmpty(message.Location) ? string.Empty : $" ({message.Location})")}");
        created.WebError += (_, error) => Log($"{prefix}[pageerror] {error.Error}");
        created.RequestFailed += (_, request) => Log($"{prefix}[requestfailed] {request.Method} {request.Url}: {request.Failure}");
        return created;
    }

    private void Log(string line)
    {
        consoleLines.Enqueue($"{Session.TimeProvider.GetUtcNow().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {Redact(WithoutUrlQueries(line))}");
    }

    // Ends the group of a check that failed, with its reason in a group of its own. The check's exception is the one that
    // counts: a trace that takes no group any more (the page or the browser is gone) is only logged.
    private async Task EndFailedVerificationAsync(IBrowserContext traced, string reason)
    {
        try
        {
            await traced.Tracing.GroupAsync(TimelineBuilder.FailedMarker + reason);
            await traced.Tracing.GroupEndAsync();
            await traced.Tracing.GroupEndAsync();
        }
        catch (PlaywrightException exception)
        {
            Session.Logger.LogDebug(exception, "{Test}: the trace did not take a failed check.", Test.DisplayName);
        }
    }

    // Redacted first, like a failure: a line break taken out of a secret or its cut end would leave a part of it.
    private string ShownSentence(string sentence)
    {
        var line = string.Join(' ', RedactFailure(sentence).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxSentenceLength ? line : $"{line.AsSpan(0, MaxSentenceLength)}…";
    }

    // The first line of an exception's message that says something, or its type.
    private static string FirstLine(Exception exception)
    {
        return exception.Message.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? exception.GetType().Name;
    }

    // The text without the secrets of AddSecret.
    private string WithoutScopeSecrets(string text)
    {
        return secretRedactor is { } scoped ? scoped.Redact(text) : text;
    }

    // What the screenshot at the end covers: each element of the page whose text has a secret of AddSecret in one of its
    // forms, e.g. the API key in a dialog that a failed test left open, and each embedded document whole. A search inside
    // the frames would lose the picture to one that does not answer or that navigates meanwhile. Texts, not one regular
    // expression of all the forms: Playwright compares a text without regard to its white space, and an expression of a
    // long secret, such as a PEM key, overflows the stack of .NET. What is no text of an element stays visible (a value in
    // a field, a placeholder), and so do a part of a secret and one nobody registered.
    private ILocator[] SecretElements(IPage current)
    {
        return secretRedactor is { Shapes.Count: > 0 } scoped
            ? [.. scoped.Shapes.Select(shape => current.GetByText(shape)), current.Locator("iframe, frame, object, embed")]
            : [];
    }

    // The report's failure and output without the secrets of AddSecret (CreateReport applied the session's Redact).
    private TestResultReport WithoutScopeSecrets(TestResultReport report)
    {
        if (secretRedactor is not { } scoped)
        {
            return report;
        }

        return report with
        {
            Failure = report.Failure is { } failure
                ? failure with { Message = scoped.RedactParts(failure.Message), StackTrace = failure.StackTrace is null ? null : scoped.RedactParts(failure.StackTrace) }
                : null,
            Output = report.Output is null ? null : scoped.Redact(report.Output),
        };
    }

    private async Task<TestResultReport> EndCoreAsync(TestOutcome outcome, Exception? exception, string? output, bool reportResult)
    {
        await CompleteStepsAsync();

        outcome = AutomationOutcomes.Refine(outcome, exception);
        var failed = AutomationOutcomes.KeepsFailureArtifacts(outcome);
        var execution = Session.Settings.Execution;
        var duration = Session.TimeProvider.GetUtcNow() - StartedAt;

        if (recorder is { } recording)
        {
            await TryAsync("holding the last frame of the recording", recording.HoldEndAsync);
        }

        if (tracing && context is { } unfinished)
        {
            // A check that still runs (the test ran into its timeout or was cancelled) did not pass: without a reason, the
            // trace would end its group like that of a passed one.
            for (var open = Volatile.Read(ref openChecks); open > 0; open--)
            {
                await EndFailedVerificationAsync(unfinished, "the test ended before the check did");
            }
        }

        if (tracing && stepOpen && context is { } grouped)
        {
            stepOpen = false;
            await TryAsync("the end of the last step", () => grouped.Tracing.GroupEndAsync());
        }

        if (recorder is { } stopping)
        {
            await TryAsync("the recording", async () =>
            {
                await stopping.StopAsync();
                if (stopping.VideoPath is { } video)
                {
                    Artifacts.Add(video, ArtifactKind.Video);
                }
            });
        }

        if (page is { } currentPage && Keeps(execution.Screenshot, failed))
        {
            await TryAsync("the screenshot", async () =>
            {
                var path = Artifacts.GetPath(failed ? "failure.png" : "final.png");
                await currentPage.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true, Timeout = 10_000, Mask = SecretElements(currentPage) });
                Artifacts.Add(path, ArtifactKind.Screenshot);
            });
        }

        string? tracePath = null;
        var keepsTrace = Keeps(execution.Trace, failed);
        if (tracing && context is { } tracedContext)
        {
            await TryAsync("the trace", async () =>
            {
                if (keepsTrace || recorder is not null)
                {
                    var path = Artifacts.GetPath("trace.zip");
                    await tracedContext.Tracing.StopAsync(new TracingStopOptions { Path = path });
                    tracePath = path;
                    if (keepsTrace)
                    {
                        Artifacts.Add(path, ArtifactKind.Trace);
                    }
                }
                else
                {
                    await tracedContext.Tracing.StopAsync();
                }
            });
        }

        var publishes = false;
        if (recorder?.VideoPath is { } videoPath)
        {
            var timelineWritten = false;
            await TryAsync("the timeline of the recording", async () => timelineWritten = await WriteTimelineAsync(tracePath, videoPath, outcome));
            if (timelineWritten && outcome == TestOutcome.Passed && Session.ReviewsRecordings)
            {
                await TryAsync("the QA review of the recording", () => ReviewRecordingAsync(RecordingMedium.Page));
            }

            publishes = timelineWritten && outcome == TestOutcome.Passed && Session.RecordingPublishers.Count > 0;

            if (tracePath is { } readTrace && !keepsTrace)
            {
                await TryAsync("removing the trace of the recording", () =>
                {
                    Session.FileSystem.File.Delete(readTrace);
                    return Task.CompletedTask;
                });
            }
        }

        // Before the browser is released: the terminal is rendered in it.
        if (terminal is { HasRuns: true } recordedTerminal)
        {
            var written = false;
            await TryAsync("the terminal recording", async () => written = await WriteTerminalRecordingAsync(recordedTerminal, outcome));
            if (written && outcome == TestOutcome.Passed && Session.ReviewsRecordings)
            {
                await TryAsync("the QA review of the recording", () => ReviewRecordingAsync(RecordingMedium.Terminal));
            }

            publishes = written && outcome == TestOutcome.Passed && Session.RecordingPublishers.Count > 0;
        }

        // After the trace stopped, so reading the storage state is not one of the test's traced actions.
        await KeepSignInsAsync();
        await CloseContextsAsync();
        await KeepVideoAsync(Keeps(execution.Video, failed));

        if (WritesModels(failed))
        {
            await TryAsync(InputModelFile.FileName, WriteInputModelAsync);
            await TryAsync(OutputModelFile.FileName, () => WriteOutputModelAsync(outcome));
        }

        if (!consoleLines.IsEmpty)
        {
            // The secrets of AddSecret once more: a line may be older than its secret.
            await TryAsync("console.log", () => Artifacts.WriteTextAsync("console.log", WithoutScopeSecrets(string.Join('\n', consoleLines) + "\n"), ArtifactKind.ConsoleLog, CancellationToken.None));
        }

        var values = new Dictionary<string, string>(lease?.Properties ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        if (user is not null)
        {
            values[TestRunProperties.User] = user.Fingerprint;
        }

        if (lease?.RemoteSessionName is { } remoteSession)
        {
            values[TestRunProperties.RemoteSession] = remoteSession;
        }

        foreach (var (key, value) in properties)
        {
            values[key] = value;
        }

        var report = WithStep(WithoutScopeSecrets(Session.CreateReport(Test, outcome, StartedAt, duration, Attempt, exception, output, Artifacts.Artifacts, values, browser: options.Browser || lease is not null)));
        await ReleaseAsync(report);

        // After the release: the upload needs the files only, so the browser and the user are free for the next test.
        if (publishes)
        {
            await TryAsync("publishing the recording", PublishRecordingAsync);
        }

        if (reportResult)
        {
            Session.Report(report);
        }

        return report;
    }

    // The failure names the step that was running: "Step 4 · Click Create: <message>".
    private TestResultReport WithStep(TestResultReport report)
    {
        RecordedStep? last;
        lock (gate)
        {
            last = steps.Count == 0 ? null : steps[^1];
        }

        if (last is null || report.Failure is not { } failure || report.Outcome == TestOutcome.Skipped)
        {
            return report;
        }

        return report with { Failure = failure with { Message = $"{Redact(last.Label)}: {failure.Message}" } };
    }

    // The video, captions, chapters, SRT, timeline, input and output models and review of the recording to every
    // publisher; the cases each published go to recordings.jsonl. A publisher that fails is logged and leaves the others.
    private async Task PublishRecordingAsync()
    {
        var files = Artifacts.Artifacts
            .Where(artifact => artifact.Name is RecordingFileName or CastFileName or LogFileName
                || artifact.Kind is ArtifactKind.Subtitles or ArtifactKind.Timeline or ArtifactKind.Review or ArtifactKind.InputModel or ArtifactKind.OutputModel)
            .ToList();
        var submission = new RecordingSubmission(Test, Session.Settings.Recording.Commit ?? "local", StartedAt, files);
        foreach (var publisher in Session.RecordingPublishers)
        {
            await TryAsync($"publishing the recording to {publisher.System}", async () =>
            {
                var publications = await publisher.PublishAsync(submission, CancellationToken.None);
                Session.LogPublications(Test, publications);
                foreach (var failed in publications.Where(publication => publication.Error is not null))
                {
                    Session.Logger.LogWarning("{Test}: publishing the recording to {System} case {Case} failed: {Error}", Test.DisplayName, failed.System, failed.CaseId, failed.Error);
                }
            });
        }
    }

    // timeline.json, recording.vtt, chapters.vtt and recording.srt from the trace of the recording; false when there is
    // nothing to build them from.
    private async Task<bool> WriteTimelineAsync(string? tracePath, string videoPath, TestOutcome outcome)
    {
        if (tracePath is null || !Session.FileSystem.File.Exists(tracePath))
        {
            Session.Logger.LogWarning("{Test}: the recording has no trace, so it gets no timeline or captions.", Test.DisplayName);
            return false;
        }

        var log = await TraceReader.ReadAsync(Session.FileSystem, tracePath);
        var input = await TimelineInputAsync(videoPath, outcome);
        if (TimelineBuilder.Build(log, input, Redact) is not { } timeline)
        {
            Session.Logger.LogWarning("{Test}: the trace of the recording has no screencast start, so it gets no timeline or captions.", Test.DisplayName);
            return false;
        }

        await WriteTimelineFilesAsync(timeline);
        return true;
    }

    // recording.cast, recording.webm (rendered in the scope's browser, acquired for it) and the timeline and captions of
    // a terminal recording.
    private async Task<bool> WriteTerminalRecordingAsync(TerminalRecorder recorded, TestOutcome outcome)
    {
        var settings = Session.Settings.Recording;
        var composition = TerminalComposer.Compose(recorded.Entries, settings.Terminal, Redact);
        await Artifacts.WriteTextAsync(CastFileName, AsciicastWriter.Write(composition, settings.Terminal.Columns, settings.Terminal.Rows, Test.DisplayName, StartedAt), ArtifactKind.Other);
        await Artifacts.WriteTextAsync(LogFileName, TerminalLog.Write(recorded.Entries, Test.DisplayName, StartedAt, Redact), ArtifactKind.Other);

        if (lease is null)
        {
            await AcquireBrowserAsync(CancellationToken.None);
        }

        var videoPath = Artifacts.GetPath(RecordingFileName);
        var rendering = await TerminalRenderer.RenderAsync(Browser.Browser, composition, settings, Test.DisplayName, videoPath);
        Artifacts.Add(videoPath, ArtifactKind.Video);

        var timeline = TerminalTimeline.Build(composition, await TimelineInputAsync(videoPath, outcome), rendering.OffsetMs, rendering.DurationMs, Redact);
        await WriteTimelineFilesAsync(timeline);
        return true;
    }

    private async Task<TimelineInput> TimelineInputAsync(string videoPath, TestOutcome outcome)
    {
        var settings = Session.Settings.Recording;
        var selected = Session.RecordingSelection?.Find(Test, Session.ContextOptions.IsMobile);
        var source = selected?.Source is { Length: > 0 } path ? new TimelineSource(path, selected.Line) : null;
        var cases = await TimelineCasesAsync();
        return new TimelineInput(Test, TimelineRunOf(), Session.FileSystem.Path.GetFileName(videoPath), new TimelineSize(settings.Width, settings.Height), Steps, outcome, selected?.SourceHash, source, cases);
    }

    // review.json of a recorded test that passed, against each case it links: the checks, and the reviewer's verdicts
    // when the session has a reviewer and a step needs judging; one line per case in reviews.jsonl of the run. A reviewer
    // that fails leaves its error in the review and the checks; it never fails the test.
    private async Task ReviewRecordingAsync(RecordingMedium medium)
    {
        if (writtenTimeline is not { } recorded || Test.Cases.Count == 0)
        {
            return;
        }

        var cases = new List<CaseReview>(Test.Cases.Count);
        var usages = new List<ReviewUsage>();
        foreach (var link in Test.Cases)
        {
            var (named, details) = await NamedCaseAsync(link);
            var timelineCase = recorded.Test.Cases.FirstOrDefault(item => item.Id == named.Id && item.System == named.System);
            if (details is null || details.Steps.Count == 0)
            {
                cases.Add(RecordingReviewBuilder.Unreadable(details is null ? link : link with { Id = details.Id }, timelineCase));
                continue;
            }

            RecordingReview? reviewed = null;
            var error = Session.ReviewerUnavailable;
            if (Session.RecordingReviewer is { } reviewer && RecordingReviewBuilder.NeedsReviewer(details, recorded))
            {
                try
                {
                    reviewed = await reviewer.ReviewAsync(RecordingReviewBuilder.Request(Test, medium, details, recorded, Redact), CancellationToken.None);
                    if (reviewed.Usage is { } usage)
                    {
                        usages.Add(usage);
                    }
                }
                catch (Exception exception)
                {
                    // A call the model answered still cost its tokens.
                    if (exception is RecordingReviewException { Usage: { } spent })
                    {
                        usages.Add(spent);
                    }

                    error = Redact($"{reviewer.Name} did not review case {link.Id}: {exception.Message}");
                    Session.Logger.LogWarning("{Test}: {Error}", Test.DisplayName, error);
                }
            }

            cases.Add(RecordingReviewBuilder.Review(details, link, timelineCase, recorded, reviewed, error));
        }

        var reviewerRecord = Session.RecordingReviewer is { } used
            ? new ReviewerRecord(
                used.Name,
                used.Model,
                usages.Count == 0 ? null : usages.Sum(usage => usage.InputTokens),
                usages.Count == 0 ? null : usages.Sum(usage => usage.OutputTokens),
                usages.Count == 0 ? null : usages.Sum(usage => usage.CacheReadInputTokens),
                usages.Count == 0 ? null : usages.Sum(usage => usage.CacheCreationInputTokens))
            : null;
        var review = new RecordingReviewFile(
            RecordingReviewFile.SchemaName,
            new ReviewedTest(recorded.Test.Id, recorded.Test.Class, recorded.Test.Method, recorded.Test.DisplayName),
            recorded.Run.Commit,
            Session.TimeProvider.GetUtcNow(),
            reviewerRecord,
            Session.RecordingReviewer is null ? Session.ReviewerUnavailable : null,
            cases);

        await Artifacts.WriteTextAsync(RecordingReviewFile.FileName, Redact(JsonSerializer.Serialize(review, TimelineJsonContext.Default.RecordingReviewFile)), ArtifactKind.Review);
        Session.LogReview(Test, review, Redact);
    }

    private async Task WriteTimelineFilesAsync(RecordingTimeline timeline)
    {
        writtenTimeline = timeline;
        var settings = Session.Settings.Recording;
        await Artifacts.WriteTextAsync("timeline.json", JsonSerializer.Serialize(timeline, TimelineJsonContext.Default.RecordingTimeline), ArtifactKind.Timeline);
        await Artifacts.WriteTextAsync("recording.vtt", CaptionWriter.Captions(timeline, settings.MinCaptionMs), ArtifactKind.Subtitles);
        await Artifacts.WriteTextAsync("chapters.vtt", CaptionWriter.Chapters(timeline), ArtifactKind.Subtitles);
        await Artifacts.WriteTextAsync("recording.srt", CaptionWriter.Srt(timeline, settings.MinCaptionMs), ArtifactKind.Subtitles);
    }

    // The test's cases with their titles and links from the session's step sources (read once per case).
    private async Task<IReadOnlyList<TimelineCase>> TimelineCasesAsync()
    {
        var cases = new List<TimelineCase>();
        foreach (var link in Test.Cases)
        {
            cases.Add((await NamedCaseAsync(link)).Case);
        }

        return cases;
    }

    // The case of a link as the timeline names it, by its own id: a source that resolved the link's alias to its case
    // (SCH-TYP-06 for 491) names the case and its system; otherwise the link's id and system stay.
    private async Task<(TimelineCase Case, TestCaseDetails? Details)> NamedCaseAsync(TestCaseLink link)
    {
        var found = Session.CaseSteps is { } catalog ? await catalog.FindLinkedCaseAsync(link) : null;
        var details = found?.Details;
        var resolved = details is not null && !string.Equals(details.Id, link.Id, StringComparison.Ordinal);
        return (new TimelineCase(resolved ? found!.System : link.System, details?.Id ?? link.Id, details?.Title, details?.Url?.AbsoluteUri), details);
    }

    private TimelineRun TimelineRunOf()
    {
        var run = Session.Run.Properties;
        var viewport = Session.ContextOptions.Viewport;
        var recording = Session.Settings.Recording;
        return new TimelineRun(
            Session.RunId,
            recording.Commit ?? run.GetValueOrDefault(TestRunProperties.Sha),
            recording.Branch ?? run.GetValueOrDefault(TestRunProperties.Branch),
            recording.PullRequest,
            run.GetValueOrDefault(TestRunProperties.Target),
            run.GetValueOrDefault(TestRunProperties.Profile),
            run.GetValueOrDefault(TestRunProperties.Engine),
            Session.ContextOptions.Device,
            RuntimeInformation.OSDescription,
            viewport is null ? null : new TimelineSize(viewport.Width, viewport.Height),
            StartedAt,
            Attempt);
    }

    // Every context that started signed in from the cache, whatever the outcome: one that shows the user signed out drops
    // the user's cached state (so a test that signs out on purpose leaves no dead state behind); one that is still
    // signed in hands its refreshed sign-in to the cache, because identity providers that rotate refresh tokens retire
    // the cached token at the test's first page load. A refresh that fails drops the state too: it may hold a token the
    // test used up.
    private async Task KeepSignInsAsync()
    {
        if (Session.StorageStates is not { } cache)
        {
            return;
        }

        (IBrowserContext Context, TestUser User)[] contexts;
        lock (gate)
        {
            contexts = [.. signedInContexts];
        }

        foreach (var (signedIn, signedInUser) in contexts)
        {
            await TryAsync("keeping the sign-in", async () =>
            {
                var shown = ReferenceEquals(signedIn, context) ? page : signedIn.Pages.Count > 0 ? signedIn.Pages[0] : null;
                if (shown is not null && await cache.Flow.IsSignedOutAsync(shown, CancellationToken.None))
                {
                    cache.Invalidate(signedInUser);
                    return;
                }

                try
                {
                    await cache.RefreshAsync(signedInUser, signedIn);
                }
                catch
                {
                    cache.Invalidate(signedInUser);
                    throw;
                }
            });
        }
    }

    private async Task KeepVideoAsync(bool keep)
    {
        if (videoDirectory is null)
        {
            return;
        }

        if (page?.Video is { } video)
        {
            await TryAsync("the video", async () =>
            {
                if (keep)
                {
                    var path = Artifacts.GetPath("video.webm");
                    await video.SaveAsAsync(path);
                    Artifacts.Add(path, ArtifactKind.Video);
                }

                await video.DeleteAsync();
            });
        }

        await TryAsync("the raw video directory", () =>
        {
            if (Session.FileSystem.Directory.Exists(videoDirectory))
            {
                Session.FileSystem.Directory.Delete(videoDirectory, recursive: true);
            }

            return Task.CompletedTask;
        });
    }

    private async Task CloseContextsAsync()
    {
        // The flag and the list under one lock: a NewContextAsync that finishes now either finds its context on this list
        // or the flag set, and closes the context itself.
        IBrowserContext[] contexts;
        lock (gate)
        {
            if (contextsClosed != 0)
            {
                return;
            }

            contextsClosed = 1;
            contexts = [.. extraContexts];
        }

        foreach (var extra in contexts)
        {
            await TryAsync("closing a context", () => extra.CloseAsync());
        }

        if (context is { } main)
        {
            await TryAsync("closing the context", () => main.CloseAsync());
        }
    }

    private async Task ReleaseAsync(TestResultReport? report)
    {
        if (Interlocked.Exchange(ref released, 1) != 0)
        {
            return;
        }

        // After the test's clean-up, which may still call the API with them.
        HttpClient[] open;
        lock (gate)
        {
            clientsDisposed = true;
            open = [.. clients];
            clients.Clear();
        }

        foreach (var client in open)
        {
            await TryAsync("disposing an HTTP client", () =>
            {
                client.Dispose();
                return Task.CompletedTask;
            });
        }

        // After an acquisition of OpenBrowserAsync that is still running, which then finds the scope released.
        await browserGate.WaitAsync();
        BrowserLease? current;
        try
        {
            current = lease;
        }
        finally
        {
            browserGate.Release();
        }

        if (current is not null)
        {
            await TryAsync("releasing the browser", () => Session.BrowserProvider.ReleaseAsync(current, report, CancellationToken.None).AsTask());
        }

        if (user is not null)
        {
            Session.Users.Return(user);
        }

        foreach (var other in ExtraUsers)
        {
            Session.Users.Return(other);
        }
    }

    // <run> in its three forms (as is, with _ for -, and that in upper case, as keys of the key/value store and names of
    // variables have it), <base-url>, and the names of the target as whole tokens.
    private void RegisterOwnPlaceholders()
    {
        var runId = Session.RunId;
        var underscored = runId.Replace('-', '_');
        Placeholders.Set("run", runId, underscored, underscored.ToUpperInvariant());
        if (BaseUrl() is { Length: > 0 } baseUrl)
        {
            Placeholders.Set("base-url", baseUrl);
        }

        foreach (var (name, value) in Session.TargetPlaceholders)
        {
            Placeholders.SetTarget(name, value);
        }
    }

    // The target's address without user info, query, fragment and trailing '/'.
    private string? BaseUrl()
    {
        var target = Session.Settings.Target.BaseUrl;
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        return Uri.TryCreate(target, UriKind.Absolute, out var uri)
            ? new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty, Query = string.Empty, Fragment = string.Empty }.Uri.AbsoluteUri.TrimEnd('/')
            : target.TrimEnd('/');
    }

    private async Task CompleteStepsCoreAsync()
    {
        try
        {
            if (page is { } current)
            {
                await Output.ObservePageAsync(current);
            }
        }
        catch (Exception exception)
        {
            Session.Logger.LogWarning(exception, "{Test}: the snapshot of the last step failed.", Test.DisplayName);
        }
        finally
        {
            Output.Close();
        }
    }

    // A scope that is recorded with Output:Enabled: always in recording mode, whose sets are published with both files,
    // else as Output:Keep says.
    private bool WritesModels(bool failed)
    {
        var settings = Session.Settings;
        return options.Record && settings.Output.Enabled && (settings.Recording.Enabled || Keeps(settings.Output.Keep, failed));
    }

    private async Task WriteInputModelAsync()
    {
        var model = options.Variant is { } variant
            ? new InputModelFile.DeclaredModel($"{Test.ClassName}.json", variant.Method, variant.Name, variant.ModelHash, variant.Model)
            : null;
        var run = new InputModelFile.RunFacts(Session.RunId, Session.Seed, Data.Seed, Session.Settings.Profile, BaseUrl(), user?.Fingerprint)
        {
            Names = Session.TargetPlaceholders.ToDictionary(pair => pair.Key, object? (pair) => pair.Value, StringComparer.Ordinal),
        };
        var file = new InputModelFile(ModelTest.Of(Test), Attempt, model, Placeholders.Values, run);
        await Artifacts.WriteTextAsync(InputModelFile.FileName, file.Write(Redact), ArtifactKind.InputModel, CancellationToken.None);
    }

    private async Task WriteOutputModelAsync(TestOutcome outcome)
    {
        var layout = options.Browser ? (Session.ContextOptions.IsMobile ? OutputModelFile.PhoneLayout : OutputModelFile.DesktopLayout) : null;
        var file = new OutputModelFile(ModelTest.Of(Test), Attempt, layout, outcome, Output.Build(Redact, Placeholders));
        await Artifacts.WriteTextAsync(OutputModelFile.FileName, file.Write(Redact), ArtifactKind.OutputModel, CancellationToken.None);
    }

    private void Warn(string message)
    {
        Session.Logger.LogWarning("{Test}: {Warning}", Test.DisplayName, message);
    }

    private async Task TryAsync(string step, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Session.Logger.LogWarning(exception, "{Test}: {Step} failed.", Test.DisplayName, step);
        }
    }
}
