using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// Runs the body of an AutomationTest, with the executor the test has of its own when there is one, and replaces an
// exception whose text holds a secret of the test's scope (FailureMasking) before TUnit sees it. The filter decides, so an
// exception without one is never caught here.
internal sealed class FailureMaskingExecutor(ITestExecutor? own) : ITestExecutor
{
    public async ValueTask ExecuteTest(TestContext context, Func<ValueTask> action)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            await (own is null ? action() : own.ExecuteTest(context, action));
        }
        catch (Exception exception) when (context.Metadata.TestDetails.ClassInstance is AutomationTest test && FailureMasking.Mask(exception, test.RedactFailure) is { } masked)
        {
            throw masked;
        }
    }
}
