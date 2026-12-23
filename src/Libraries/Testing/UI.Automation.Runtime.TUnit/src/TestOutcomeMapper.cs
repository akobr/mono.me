using TUnit.Core;
using TUnit.Core.Exceptions;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// TUnit's verdict as a TestOutcome. A failure caused by a missing user or browser is Blocked; a skip from a hook or the
// test body (SkipTestException) is Skipped whatever the state says.
public static class TestOutcomeMapper
{
    public static TestOutcome Map(TestResult? result)
    {
        return result is null ? TestOutcome.Failed : Map(result.State, result.Exception);
    }

    public static TestOutcome Map(TestState state, Exception? exception)
    {
        var cause = Unwrap(exception);
        if (cause is SkipTestException)
        {
            return TestOutcome.Skipped;
        }

        var outcome = state switch
        {
            TestState.Passed => TestOutcome.Passed,
            TestState.Skipped => TestOutcome.Skipped,
            TestState.Timeout => TestOutcome.Timeout,
            TestState.Cancelled => TestOutcome.Cancelled,

            // Failed, and a test that ended without reaching a final state.
            _ => TestOutcome.Failed,
        };

        return AutomationOutcomes.Refine(outcome, cause);
    }

    // The exception that failed the test, without the wrappers TUnit puts around hook failures: BeforeTestException and
    // AfterTestException carry it as the inner exception, TestExecutionException as TestException (or the last of its hook
    // exceptions). For one that an AutomationTest shows without its secrets it is the exception that was thrown
    // (FailureMasking), with them: read its type, and redact its text before it is shown.
    public static Exception? Unwrap(Exception? exception)
    {
        for (var depth = 0; depth < 8 && exception is not null; depth++)
        {
            var inner = exception is AggregateException { InnerExceptions: [var only] } ? only : InnerOf(exception);
            if (inner is null)
            {
                return exception;
            }

            exception = inner;
        }

        return exception;
    }

    // As Unwrap, but an AggregateException stays: the object that the test or its clean-up threw.
    internal static Exception Thrown(Exception exception)
    {
        for (var depth = 0; depth < 8 && InnerOf(exception) is { } inner; depth++)
        {
            exception = inner;
        }

        return exception;
    }

    // What a wrapper of TUnit or a masked failure stands for; null for any other exception.
    private static Exception? InnerOf(Exception exception)
    {
        return exception switch
        {
            BeforeTestException or AfterTestException => exception.InnerException,
            TestExecutionException { TestException: { } test } => test,

            // The hook that ends the test runs after the After(Test) hooks of the derived classes, so the last exception is
            // that of the failed CleanUpAsync, which decided the result. Only an AfterEvery(Test) hook runs later.
            TestExecutionException { HookExceptions: [.., var last] } => last,
            _ => FailureMasking.OriginalOf(exception),
        };
    }
}
