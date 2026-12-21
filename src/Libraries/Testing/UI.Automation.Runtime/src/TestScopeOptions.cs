using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.Users;

namespace _42.Testing.UI.Automation.Runtime;

public sealed class TestScopeOptions
{
    // The user the test leases from the pool for its duration.
    public UserRequirement User { get; set; } = UserRequirement.Any;

    // False for a test that needs no user at all (e.g. a public page). A leased user also bounds the parallelism.
    public bool LeaseUser { get; set; } = true;

    // Whether BeginAsync opens the test's browser context and page (a lease of the session's browser). False for a test
    // without a browser (e.g. one that runs a command line): BeginAsync leases the user and creates the data and the
    // artifacts collector only; Browser, Context and Page throw; the Execution policies of the screenshot, trace and video
    // do not apply, and the artifacts are what the test attaches (TestScope.AttachTextAsync, TestScope.Artifacts). Such
    // a test opens a browser when it needs one (TestScope.OpenBrowserAsync).
    public bool Browser { get; set; } = true;

    // Start the context signed in as the user (cached storage state); false for a test that signs in itself.
    // Ignored for Target:SignIn None and without Browser; needs LeaseUser.
    public bool SignedIn { get; set; } = true;

    // Whether the page is recorded when the session records (Recording:Enabled); false for a scope that is not a test of
    // its own, such as the target check.
    public bool Record { get; set; } = true;

    // The variant of the test's JSON models (ScenarioModels), which input.json declares and whose location starts the
    // problems of Placeholders.Fill; null for a test without JSON models.
    public ScenarioVariant? Variant { get; set; }

    // 1-based; the engine adapter passes its retry attempt + 1.
    public int Attempt { get; set; } = 1;

    // When the engine started the test; the scope's creation when unset.
    public DateTimeOffset? StartedAt { get; set; }

    // The engine's cancellation of the test itself (e.g. the run was stopped), when BeginAsync gets another token: one
    // that also ends when a budget of the engine runs out (e.g. TUnit's hook timeout). A start that this budget ended
    // fails like a pool or a browser that did not deliver in time (Blocked: UserLeaseException, BrowserUnavailableException;
    // a TimeoutException for a later step), not as a cancelled test. Unset: a cancelled start is a cancelled test.
    public CancellationToken? TestCancellation { get; set; }
}
