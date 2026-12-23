using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// On AutomationTest, so on every test that derives from it: the exception of the test's body leaves the test without the
// secrets of its scope (FailureMaskingExecutor). A test has one executor in TUnit, and [TestExecutor<T>], [Culture] or
// [STAThreadExecutor] of a derived class or a method would replace this one. So this attribute sets its own last and runs
// the test's own inside it: TUnit calls the scoped receivers after the others and in their Order, and the scope of its own
// keeps it beside [TestExecutor<T>].
//
// A retry predicate of the project ([Retry] or an attribute that derives from it) still gets the exception that was
// thrown, so it reads its type and its message as if nothing was masked. That of a failed clean-up reaches it without
// TUnit's wrappers of a hook too, as RetryPolicy.WillRetryAsync asks it: with two answers the attempt would be the last
// one for TUnit and not for the adapter, which would not report it.
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class MaskedFailuresAttribute : Attribute, ITestDiscoveryEventReceiver, ITestRegisteredEventReceiver, IScopedAttribute
{
    public Type ScopeType => typeof(MaskedFailuresAttribute);

    public int Order => int.MaxValue;

    public ValueTask OnTestDiscovered(DiscoveredTestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.TestContext.Execution.RetryFunc is { } own)
        {
            context.SetRetryLimit(context.TestDetails.RetryLimit, (test, exception, attempt) => own(test, TestOutcomeMapper.Thrown(exception), attempt));
        }

        return default;
    }

    public ValueTask OnTestRegistered(TestRegisteredContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.SetTestExecutor(new FailureMaskingExecutor(context.DiscoveredTest.TestExecutor));
        return default;
    }
}
