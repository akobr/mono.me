using _42.Testing.UI.Automation.Runtime.Users;
using TUnit.Core;
using TUnit.Core.Exceptions;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

public sealed class FailureMaskingTests
{
    private const string Secret = "sample-key.0123456789abcdef";

    [Fact]
    public void Mask_LeavesAnExceptionWithoutASecret()
    {
        var exception = Thrown(new InvalidOperationException("The row did not show.", new FormatException("No date.")));

        FailureMasking.Mask(exception, Redact).ShouldBeNull();
        FailureMasking.Shown(exception, Redact).ShouldBeSameAs(exception);
        FailureMasking.OriginalOf(exception).ShouldBeNull();
        FailureMasking.OriginalOf(null).ShouldBeNull();
    }

    [Fact]
    public void Mask_ShowsTheMessageAndTheStackTrace_WithoutTheSecret_AndNamesTheType()
    {
        var exception = Thrown(new FormatException($"The page shows {Secret}."));

        var masked = FailureMasking.Mask(exception, Redact).ShouldNotBeNull();

        masked.Message.ShouldBe($"The page shows ***.{Environment.NewLine}(System.FormatException, shown without its secrets)");
        masked.StackTrace.ShouldBe(exception.StackTrace);
        masked.StackTrace.ShouldNotBeNull().ShouldContain(nameof(Thrown));
        masked.InnerException.ShouldBeNull();
        masked.ToString().ShouldBe(exception.ToString().Replace(Secret, "***", StringComparison.Ordinal));
        FailureMasking.OriginalOf(masked).ShouldBeSameAs(exception);
    }

    // TUnit prints the messages and the traces of the inner exceptions too, so the masked one has none and tells them itself.
    [Fact]
    public void Mask_TellsTheInnerExceptions_WhenOneOfThemHoldsTheSecret()
    {
        var inner = Thrown(new ArgumentException($"The dialog holds {Secret}."));
        var exception = Thrown(new InvalidOperationException("The dialog did not close.", inner));

        var masked = FailureMasking.Mask(exception, Redact).ShouldNotBeNull();

        masked.InnerException.ShouldBeNull();
        masked.Message.ShouldBe(string.Join(
            Environment.NewLine,
            "The dialog did not close.",
            " ---> System.ArgumentException: The dialog holds ***.",
            "(System.InvalidOperationException, shown without its secrets)"));
        masked.StackTrace.ShouldBe($"{exception.StackTrace}{Environment.NewLine}--- Inner exception stack trace (System.ArgumentException) ---{Environment.NewLine}{inner.StackTrace}");
    }

    [Fact]
    public void Mask_TellsEveryExceptionOfAnAggregate()
    {
        var exception = new AggregateException("Two requests failed.", new FormatException("The first."), new ArgumentException($"The second of {Secret}."));

        var masked = FailureMasking.Mask(exception, Redact).ShouldNotBeNull();

        masked.Message.ShouldContain(" ---> System.FormatException: The first.");
        masked.Message.ShouldContain(" ---> System.ArgumentException: The second of ***.");
        masked.Message.ShouldNotContain(Secret);
        masked.InnerException.ShouldBeNull();
    }

    // The text an exception shows only in its ToString counts too: the reports print it for some failures.
    [Fact]
    public void Mask_MasksASecretThatOnlyToStringShows()
    {
        var masked = FailureMasking.Mask(new DetailedException(), Redact).ShouldNotBeNull();

        masked.Message.ShouldStartWith("The request failed.");
        masked.ToString().ShouldBe("The request failed. Authorization: ApiKey ***");
    }

    // TUnit tells a timeout, a cancellation and an assertion by the type or its name.
    [Fact]
    public void Mask_KeepsWhatTUnitReadsByType()
    {
        using var source = new CancellationTokenSource();
        var cancelled = new TaskCanceledException($"The request of {Secret} was cancelled.", null, source.Token);

        FailureMasking.Mask(new System.TimeoutException($"No {Secret}."), Redact).ShouldBeAssignableTo<System.TimeoutException>();
        FailureMasking.Mask(cancelled, Redact).ShouldBeAssignableTo<OperationCanceledException>()!.CancellationToken.ShouldBe(source.Token);
        FailureMasking.Mask(new SampleAssertionException($"Expected {Secret}."), Redact)!.GetType().Name.ShouldContain("Assertion");
        FailureMasking.Mask(new InvalidOperationException($"No {Secret}."), Redact)!.GetType().Name.ShouldNotContain("Assert");
    }

    [Fact]
    public void Mask_KeepsASkip_WithItsReasonMasked()
    {
        FailureMasking.Mask(new SkipTestException("Requires Target:Features byok."), Redact).ShouldBeNull();
        FailureMasking.Mask(new SkipTestException($"No machine has {Secret}."), Redact).ShouldBeOfType<SkipTestException>().Reason.ShouldBe("No machine has ***.");
    }

    // The outcome, the retry and the type in the report follow the exception that was thrown, also in the wrappers of TUnit.
    [Fact]
    public void AMaskedFailure_IsReadAsTheOriginal()
    {
        var blocked = new UserLeaseException($"No user signs in with {Secret}.");
        var conflict = new DataConflictException($"The key {Secret} exists already.");
        var aggregate = new AggregateException(blocked);

        TestOutcomeMapper.Unwrap(Masked(conflict)).ShouldBeSameAs(conflict);
        TestOutcomeMapper.Unwrap(new AfterTestException("AfterTest hook failed", Masked(conflict))).ShouldBeSameAs(conflict);
        TestOutcomeMapper.Unwrap(new TestExecutionException(Masked(conflict), [], [])).ShouldBeSameAs(conflict);
        TestOutcomeMapper.Unwrap(Masked(aggregate)).ShouldBeSameAs(blocked);

        TestOutcomeMapper.Map(TestState.Failed, Masked(blocked)).ShouldBe(TestOutcome.Blocked);
        TestOutcomeMapper.Map(TestState.Failed, new BeforeTestException("BeforeTest hook failed", Masked(blocked))).ShouldBe(TestOutcome.Blocked);
        TestOutcomeMapper.Map(TestState.Failed, Masked(conflict)).ShouldBe(TestOutcome.Failed);
        TestOutcomeMapper.Map(TestState.Timeout, Masked(new System.TimeoutException($"No {Secret}."))).ShouldBe(TestOutcome.Timeout);
        TestOutcomeMapper.Map(TestState.Failed, Masked(new SkipTestException($"No {Secret}."))).ShouldBe(TestOutcome.Skipped);

        RetryPolicy.ShouldRetry(Masked(conflict)).ShouldBeFalse();
        RetryPolicy.ShouldRetry(new TestExecutionException(Masked(conflict), [], [])).ShouldBeFalse();
        RetryPolicy.ShouldRetry(Masked(new SkipTestException($"No {Secret}."))).ShouldBeFalse();
        RetryPolicy.ShouldRetry(Masked(new InvalidOperationException($"No {Secret}."))).ShouldBeTrue();
    }

    private static Exception Masked(Exception exception)
    {
        return FailureMasking.Mask(exception, Redact).ShouldNotBeNull();
    }

    private static string Redact(string? text)
    {
        return (text ?? string.Empty).Replace(Secret, "***", StringComparison.Ordinal);
    }

    // The exception as a test throws it, with a stack trace.
    private static Exception Thrown(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception thrown)
        {
            return thrown;
        }
    }

    private sealed class DetailedException() : Exception("The request failed.")
    {
        public override string ToString()
        {
            return $"{Message} Authorization: ApiKey {Secret}";
        }
    }

    private sealed class SampleAssertionException(string message) : Exception(message);
}
