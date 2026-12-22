using _42.Testing.UI.Automation.Runtime.Users;
using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// A setup that tests share by a key and only read: created once per run by the first test that needs it. A test class
// takes it through a property, never through its constructor (SharedFixtureRules):
//   [ClassDataSource<AnnotationQueriesFixture>(Shared = SharedType.Keyed, Key = "annotation-queries")]
//   public required AnnotationQueriesFixture Queries { get; init; }
// The set-up runs in a scope of its own (AutomationSession.SetUpSharedAsync), which ends before the tests and is not
// reported; when it fails, every test that reads the fixture fails with its SharedFixtureException (Blocked for a missing
// user or browser) and none runs again. TUnit keeps the instance for the run and does not call InitializeAsync again.
// The data is kept, so there is no DisposeAsync: a fixture that needs one implements IAsyncDisposable itself and accepts
// the call when nothing was set up.
public abstract class SharedFixture : IAsyncInitializer, IKeyedDataSource
{
    // The key of the attribute; TUnit sets it before InitializeAsync.
    public string Key { get; set; } = string.Empty;

    // The pool user the set-up leases.
    protected virtual UserRequirement RequiredUser => UserRequirement.Any;

    // The time SetUpAsync may take, without the wait for the user.
    protected virtual TimeSpan SetUpLimit => TimeSpan.FromMinutes(5);

    // Without a session (no target, a replay, a start that failed) it returns at once: the tests then skip themselves or
    // fail in their own Before(Test) hook, and nothing is reported twice.
    public async Task InitializeAsync()
    {
        if (UiAutomationSession.Current is not { } session)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Key))
        {
            var type = GetType();
            throw new SharedFixtureException(
                $"The shared fixture {type.FullName} has no key: take it with [ClassDataSource<{type.Name}>(Shared = SharedType.Keyed, Key = \"…\")], so the tests that name one key share one set-up.",
                isBlocking: false,
                innerException: null);
        }

        await session.SetUpSharedAsync(
            IdentityOf(GetType(), Key),
            RequiredUser,
            SetUpLimit,
            SetUpAsync,
            TestSessionContext.Current?.SessionCancellationToken ?? CancellationToken.None);
    }

    // The identity of the fixture's scope: <assembly>/<class>/<key>, with the key as its method, so its files are in
    // <run>/<class>/<key>/ by the rule of a test's folder and Execution:Seed repeats its names.
    internal static TestIdentity IdentityOf(Type fixtureType, string key)
    {
        var assembly = fixtureType.Assembly.GetName().Name ?? string.Empty;
        var className = fixtureType.FullName ?? fixtureType.Name;
        return new TestIdentity($"{assembly}/{className}/{key}", key, className, key, assembly, [], []);
    }

    // Creates the data as scope.User. Names come from scope.Data, never from TestContext.Current: that is whichever test
    // came first.
    protected abstract Task SetUpAsync(TestScope scope, CancellationToken cancellationToken);
}
