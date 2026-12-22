using TUnit.Core.Exceptions;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

public sealed class RetryPolicyTests
{
    [Fact]
    public void ShouldRetry_ForAnOrdinaryFailure()
    {
        RetryPolicy.ShouldRetry(new InvalidOperationException("Locator expected to be visible")).ShouldBeTrue();
    }

    [Fact]
    public void ShouldRetry_NeverForASkip()
    {
        RetryPolicy.ShouldRetry(new SkipTestException("not configured")).ShouldBeFalse();
        RetryPolicy.ShouldRetry(new BeforeTestException("BeforeTest hook failed", new SkipTestException("not configured"))).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRetry_NeverForADataConflict_EvenWrapped()
    {
        RetryPolicy.ShouldRetry(new DataConflictException("The key exists already.")).ShouldBeFalse();
        RetryPolicy.ShouldRetry(new TestExecutionException(new DataConflictException("The key exists already."), [], [])).ShouldBeFalse();
    }

    // TUnit sets a shared fixture up once per run: a retry would fail at once with the same exception.
    [Fact]
    public void ShouldRetry_NeverForASharedFixtureWhoseSetUpFailed_EvenWrapped()
    {
        var failed = new SharedFixtureException("The shared fixture 'annotation-queries' (AnnotationQueriesFixture) was not set up on http://localhost:7071/api: InvalidOperationException: refused.", isBlocking: false, null);
        var blocked = new SharedFixtureException("The shared fixture 'annotation-queries' (AnnotationQueriesFixture) was not set up on http://localhost:7071/api: UserLeaseException: No user of Users:Pool has the role Editor.", isBlocking: true, null);

        RetryPolicy.ShouldRetry(failed).ShouldBeFalse();
        RetryPolicy.ShouldRetry(blocked).ShouldBeFalse();
        RetryPolicy.ShouldRetry(new BeforeTestException("BeforeTest hook failed", failed)).ShouldBeFalse();
        RetryPolicy.ShouldRetry(new TestExecutionException(blocked, [], [])).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRetry_NeverWhenTheSessionIsUnavailable_EvenWrapped()
    {
        var unavailable = new UiAutomationUnavailableException(
            "UI automation is not available: The target check failed: Target:Project 'nope' was not found.",
            new TargetCheckException("The target check failed: Target:Project 'nope' was not found."));

        RetryPolicy.ShouldRetry(unavailable).ShouldBeFalse();
        RetryPolicy.ShouldRetry(new BeforeTestException("BeforeTest hook failed", unavailable)).ShouldBeFalse();
    }
}
