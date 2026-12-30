using System.Runtime.ExceptionServices;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// The base class of a test on the UI automation session that needs no browser up front, e.g. one that runs a command
// line against the target. Before each attempt it leases a pool user and creates the test's scope (its data and
// artifacts); after it, the TestScope closes what the test opened, returns the users, and reports the result unless
// TUnit runs the test again. Its artifacts (what the test attaches: Scope.AttachTextAsync, Scope.Artifacts) are attached
// to TUnit's result (HTML and TRX reports). A test that needs a browser later opens one with OpenBrowserAsync; a test
// that works on a page from the start derives from UiTest. Without Target:BaseUrl every test is skipped with the README
// hint of the setup, and a derived class skips a test that does not run in the session (GetSkipReason) before the lease.
// TUnit creates an instance per attempt, so the scope belongs to one attempt; the hooks run before a derived class's own
// Before(Test) hooks.
//
// Clean up in CleanUpAsync, not in an After(Test) hook of a derived class: TUnit runs that one before EndUiTest, with the
// result still Passed, and fails the test for its exception only after every hook ran, so the report would say Passed and
// a retry would be reported a second time. An AfterEvery(Test) hook runs after EndUiTest, so the report does not know its
// failure either.
//
// The exception of the start, the body or the cleanup never leaves the test with a secret of its scope in the text
// (TestScope.RedactFailure: the settings' secrets, the pool users' e-mails and what the test registered with AddSecret): TUnit
// then gets one with *** in their place, while the outcome, the retry and the report stay those of the exception that was
// thrown (FailureMasking). TUnit still shows as they are what the test writes to the console and what a Before(Test) or
// After(Test) hook of a derived class throws.
[MaskedFailures]
public abstract class AutomationTest
{
    private TestScope? scope;

    // The leased pool user; throws for a test whose LeasesUser is false.
    protected TestUser User => Scope.User;

    protected UiAutomationSettings Settings => UiAutomationSession.Settings;

    protected AutomationSession Session => Scope.Session;

    // The generated data of this attempt, seeded from the session seed and the test id.
    protected SeededData Data => Scope.Data;

    // The placeholders of the attempt (TestScope.Placeholders): name a generated value with Set before Fill uses it.
    protected PlaceholderMap Placeholders => Scope.Placeholders;

    protected TestScope Scope => scope ?? throw new InvalidOperationException("The test has not begun; use its scope from the test body or a Before(Test) hook of the derived class.");

    // Which pool user the test leases.
    protected virtual UserRequirement RequiredUser => UserRequirement.Any;

    // False for a test that needs no user at all (a public page, a command that needs no sign-in); such a test is not
    // signed in either.
    protected virtual bool LeasesUser => true;

    // Whether the test's scope opens a browser context and a page before the test (TestScopeOptions.Browser): false
    // here, true for a UiTest. A test without one opens a browser when it needs one (OpenBrowserAsync).
    protected virtual bool UsesBrowser => false;

    // Whether the context of a test with a browser starts signed in as the user; a UiTest asks its SignedIn.
    private protected virtual bool StartsSignedIn => UsesBrowser && LeasesUser;

    [Before(HookType.Test)]
    public async Task BeginUiTest(TestContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var session = UiAutomationSession.Require();

        // A test that does not run in this session is skipped before it costs a lease, a browser context or a page; the
        // scope stays null, so the end receiver reports the skip with its reason.
        SkipWhenAsked(context, session);

        // The hook's token also ends at TUnit's hook timeout (raised over the start's budget by UiAutomationSession); a
        // start it ends is Blocked by the step that did not finish, not a cancelled test. The variant of the JSON models
        // is the one the identity names (read once per class).
        var details = context.Metadata.TestDetails;
        scope = TestScope.Create(
            session,
            TestIdentityFactory.Create(context),
            CreateScopeOptions(
                context.Execution.CurrentRetryAttempt + 1,
                context.Execution.TestStart,
                context.Execution.CancellationToken,
                TestIdentityFactory.FindVariant(details.ClassType, details.MethodName, context.Metadata.DisplayName)));

        // On failure the scope keeps the exception; After(Test) still runs and reports it. TUnit gets it without the secrets.
        try
        {
            await scope.BeginAsync(cancellationToken);
        }
        catch (Exception exception) when (FailureMasking.Mask(exception, RedactFailure) is { } masked)
        {
            throw masked;
        }
    }

    [After(HookType.Test)]
    public async Task EndUiTest(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (scope is not { } current)
        {
            // Skipped or failed before the scope existed; the end receiver reports what there is to report.
            return;
        }

        var result = context.Execution.Result;
        var exception = current.BeginException ?? TestOutcomeMapper.Unwrap(result?.Exception);
        var outcome = TestOutcomeMapper.Map(result?.State ?? TestState.Failed, exception);

        // The last step ends before the cleanup, so the output model shows what the test left, not what the cleanup did.
        await current.CompleteStepsAsync();

        // The cleanup fails an attempt that passed; after a failure or a skip, the test's own outcome is the one reported.
        var cleanupFailure = current.IsStarted ? await CleanUpCoreAsync() : null;
        var failsAttempt = cleanupFailure is not null && outcome == TestOutcome.Passed;
        if (failsAttempt)
        {
            exception = cleanupFailure;
            outcome = AutomationOutcomes.Refine(TestOutcome.Failed, cleanupFailure);
        }
        else if (cleanupFailure is not null)
        {
            UiAutomationSession.Logger.LogWarning(FailureMasking.Shown(cleanupFailure, RedactFailure), "{Test}: the cleanup failed after the test had not passed.", current.Test.DisplayName);
        }

        if (outcome == TestOutcome.Skipped)
        {
            exception = UiAutomationSession.SkipReasonOf(context, exception);
        }

        // Claimed also when TUnit runs the attempt again, so the end receiver, which runs after this hook, does not report
        // the attempt a second time: this report, with the cleanup's failure, is the one that counts (since TUnit 1.78 the
        // receiver sees a failed cleanup as the attempt's failure too, before 1.78 it saw the attempt as passed).
        var final = !await RetryPolicy.WillRetryAsync(context, failsAttempt ? cleanupFailure : null);
        var claimed = UiAutomationSession.TryClaim(current.Test, current.Attempt);
        if (!claimed)
        {
            UiAutomationSession.Logger.LogWarning("{Test} (attempt {Attempt}) was reported already; this report is not sent.", current.Test.Id, current.Attempt);
        }

        // An [Unreported] class keeps its claim and its artifacts, but its result is not sent.
        var reported = UiAutomationSession.IsReported(GetType());
        var report = await current.EndAsync(outcome, exception, UiAutomationSession.CapturedOutput(context), report: final && claimed && reported);

        foreach (var artifact in report.Artifacts)
        {
            var name = current.Attempt > 1 ? $"{artifact.Name} (attempt {current.Attempt})" : artifact.Name;
            context.Output.AttachArtifact(artifact.Path, name, $"{artifact.Kind} of {current.Test.DisplayName}");
        }

        await current.DisposeAsync();

        // TUnit fails the attempt for the cleanup's exception, as reported, and retries it per [ConfiguredRetry].
        if (failsAttempt)
        {
            ExceptionDispatchInfo.Throw(FailureMasking.Shown(cleanupFailure!, RedactFailure));
        }
    }

    // The text of a failure without the secrets of the test's scope, also once the scope has ended; as it is before there
    // is one.
    internal string RedactFailure(string? text)
    {
        return scope is { } current ? current.RedactFailure(text) : text ?? string.Empty;
    }

    // Skips the test (Skip.Test) when a recording run does not record it (Recording:Tests), or with the reason of
    // GetSkipReason, when it has one.
    internal void SkipWhenAsked(TestContext context, AutomationSession session)
    {
        if (session is { RecordingSelection: { } selection } && selection.Find(TestIdentityFactory.Create(context), session.ContextOptions.IsMobile) is null)
        {
            Skip.Test("Not selected for recording (Recording:Tests).");
        }

        if (GetSkipReason(context, session) is { } reason)
        {
            Skip.Test(reason);
        }
    }

    // The options of the attempt's scope: the user it leases, whether it opens a browser and starts signed in, and the
    // variant of its JSON models (null without them).
    internal TestScopeOptions CreateScopeOptions(int attempt, DateTimeOffset? startedAt, CancellationToken testCancellation, ScenarioVariant? variant)
    {
        var leasesUser = LeasesUser;
        var usesBrowser = UsesBrowser;
        return new TestScopeOptions
        {
            User = RequiredUser,
            LeaseUser = leasesUser,
            Browser = usesBrowser,
            SignedIn = usesBrowser && leasesUser && StartsSignedIn,
            Attempt = attempt,
            StartedAt = startedAt,
            TestCancellation = testCancellation,
            Variant = variant,
        };
    }

    // The derived class's cleanup of an attempt (e.g. a [Serial] test restoring a project setting, through the UI or a
    // command), before the result is decided; a UiTest's page is still open. Its exception fails an attempt that passed,
    // is reported as the failure and decides a retry like a failure of the test body. Not called when the scope did not
    // begin.
    protected virtual Task CleanUpAsync()
    {
        return Task.CompletedTask;
    }

    // A second pool user for the test (e.g. one who accepts an invitation); returned at the end.
    protected Task<TestUser> LeaseAnotherUserAsync(UserRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        return Scope.LeaseAnotherUserAsync(requirement, TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);
    }

    // Starts step caseStep of the case the test links ([TestCase]) and ends the one before (TestScope.StepAsync): a group
    // in the trace, the step that names a failure in the report, and in recording mode a chapter card with the case
    // step's expected result. Call it at the start of each step of the case, in order; the title is the step's action.
    protected Task Step(int caseStep, string title)
    {
        return Scope.StepAsync(title, caseStep, TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);
    }

    // A step that is not a step of the linked case (e.g. a preparation), numbered by its position.
    protected Task Step(string title)
    {
        return Scope.StepAsync(title, null, TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);
    }

    // The sentence a recording shows for the next verification instead of the generated one (TestScope.BecauseAsync).
    protected Task Because(string text)
    {
        return Scope.BecauseAsync(text, TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);
    }

    // A check of the test that is no Expect of Playwright (a downloaded file, a recorded request, the JSON of a run),
    // shown in the recording as a verification with the sentence (TestScope.VerifyAsync): it says what holds, e.g. "the
    // file is named \"acme.env\"". Without it the recording has no sign of the check. The check's exception is rethrown.
    protected Task Verify(string sentence, Func<Task> check)
    {
        return Scope.VerifyAsync(sentence, check);
    }

    // Verify for a check that throws and has nothing to wait for; await it too, because the verification goes to the
    // trace. A derived class that hides one of the two overloads hides both: C# looks in the base class only when no
    // method of the derived one fits, and a check to await fits an Action, which nobody awaits.
    protected Task Verify(string sentence, Action check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return Scope.VerifyAsync(
            sentence,
            () =>
            {
                check();
                return Task.CompletedTask;
            });
    }

    // Hides a recording's action labels until the handle is disposed, around an action that types a secret
    // (TestScope.HideActionsAsync): await using (await HideActionsAsync()) { … }.
    protected Task<IAsyncDisposable> HideActionsAsync()
    {
        return Scope.HideActionsAsync();
    }

    // A new instance of the record with each <name> of its strings and property names replaced by its value
    // (PlaceholderMap.Fill): call it once per declared model, after naming the test's keys.
    protected T Fill<T>(T record)
        where T : notnull
    {
        return Scope.Placeholders.Fill(record);
    }

    // The text with each <name> replaced by its value, e.g. an expected message of the test's code.
    protected string Fill(string text)
    {
        return Scope.Placeholders.Fill(text);
    }

    // Adds an observation of the product's answer to the output model of the attempt (TestScope.Output): a value as JSON,
    // a string of several lines as its lines. Throws for an empty name, an ILocator (use ObserveAsync) and a task (await
    // it); any other value never: what cannot be serialized records its error.
    protected void Observe(string name, object? value)
    {
        Scope.Output.Observe(name, value);
    }

    // The ARIA snapshot of the locator (kind aria), e.g. a grid or a dialog.
    protected Task ObserveAsync(string name, ILocator locator)
    {
        return Scope.Output.ObserveAsync(name, locator);
    }

    // A browser context when the test needs one (TestScope.OpenBrowserAsync), signed in as asUser when given: the
    // session's browser, acquired on demand by a test without one, or another context of a UiTest's browser. Closed at
    // the end of the attempt.
    protected Task<IBrowserContext> OpenBrowserAsync(TestUser? asUser = null)
    {
        return Scope.OpenBrowserAsync(asUser, TestContext.Current?.Execution.CancellationToken ?? CancellationToken.None);
    }

    // Why the test does not run in this session, e.g. a layout the session's viewport (session.ContextOptions.Viewport)
    // does not have, or a role that no user of the pool (session.Users) holds; null runs it. BeginUiTest asks before the
    // lease, the browser context and the page, so such a skip costs nothing, and the reason is the skip's reason in the
    // reports and results.jsonl. It runs before the scope reads RequiredUser (it may read it itself); the test's
    // categories and attributes are in context.Metadata.TestDetails.
    protected virtual string? GetSkipReason(TestContext context, AutomationSession session)
    {
        return null;
    }

    private async Task<Exception?> CleanUpCoreAsync()
    {
        try
        {
            await CleanUpAsync();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
