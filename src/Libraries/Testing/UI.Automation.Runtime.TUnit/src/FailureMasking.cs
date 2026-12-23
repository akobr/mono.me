using System.Text;
using TUnit.Core.Exceptions;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// The exception a test fails with, without the secrets in its text. TUnit prints an exception as it was thrown (the
// console, the TRX, HTML and JSON reports, GitHub's job summary), and a message often holds what the page shows: since
// Playwright 1.63 that of a failed Expect has the element's ARIA snapshot, or the whole page's when the element is
// missing. So an exception whose text the scope's RedactFailure changes is replaced by one that shows the masked message and the
// masked stack trace and has no inner exception; those of its inner exceptions are in its own text, as TUnit writes them
// for an IDE. Any other exception, the usual case, goes on as the same object.
//
// What reads an exception by its type reads the same: a cancellation stays an OperationCanceledException with its token, a
// timeout (which Playwright's waits throw too) a TimeoutException, an assertion has Assertion in its name (TUnit's rule),
// and a skip stays a skip. The library itself reads the original (OriginalOf, TestOutcomeMapper.Unwrap): the outcome, the
// retry and the failure of the report, whose text the scope redacts, are those of the exception that was thrown.
internal static class FailureMasking
{
    // An exception shown in place of another.
    private interface IMaskedFailure
    {
        // The exception that was thrown, with its secrets; TUnit prints no member it does not know.
        Exception Original { get; }
    }

    // The exception to throw in place of this one, or null when its text holds nothing to mask.
    public static Exception? Mask(Exception exception, Func<string?, string> redact)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(redact);

        if (exception is SkipTestException skip)
        {
            var reason = redact(skip.Reason);
            return string.Equals(reason, skip.Reason, StringComparison.Ordinal) ? null : new SkipTestException(reason);
        }

        var text = MaskedText.Of(exception, redact);
        if (text is null)
        {
            return null;
        }

        return exception switch
        {
            OperationCanceledException cancelled => new MaskedCanceledException(text, cancelled),
            System.TimeoutException => new MaskedTimeoutException(text, exception),
            _ when exception.GetType().Name.Contains("Assert", StringComparison.Ordinal) => new MaskedAssertionException(text, exception),
            _ => new MaskedFailureException(text, exception),
        };
    }

    // The exception as it may be shown: masked when its text holds a secret, else itself.
    public static Exception Shown(Exception exception, Func<string?, string> redact)
    {
        return Mask(exception, redact) ?? exception;
    }

    // The exception that was thrown, for one that Mask made; null for any other.
    public static Exception? OriginalOf(Exception? exception)
    {
        return (exception as IMaskedFailure)?.Original;
    }

    // The texts of a masked exception. Message: the exception's own message, a line " ---> <type>: <message>" per inner
    // exception, and a last line that names the type, which the reports show no more. StackTrace: its own, then those of
    // the inner exceptions, each under a line that names its type.
    private sealed record MaskedText(string Message, string StackTrace, string Full)
    {
        // Null when redact changes none of the texts of the exception, its ToString included.
        public static MaskedText? Of(Exception exception, Func<string?, string> redact)
        {
            var messages = new StringBuilder(exception.Message);
            var traces = new StringBuilder(exception.StackTrace);
            AppendInner(exception, messages, traces);

            var message = messages.ToString();
            var trace = traces.ToString();
            var full = exception.ToString();
            var masked = new MaskedText(redact(message), redact(trace), redact(full));
            if (masked == new MaskedText(message, trace, full))
            {
                return null;
            }

            return masked with { Message = $"{masked.Message}{Environment.NewLine}({exception.GetType().FullName}, shown without its secrets)" };
        }

        private static void AppendInner(Exception exception, StringBuilder messages, StringBuilder traces)
        {
            IEnumerable<Exception> children = exception is AggregateException aggregate
                ? aggregate.InnerExceptions
                : exception.InnerException is { } single ? [single] : [];
            foreach (var inner in children)
            {
                messages.AppendLine().Append(" ---> ").Append(inner.GetType().FullName).Append(": ").Append(inner.Message);
                if (inner.StackTrace is { Length: > 0 } trace)
                {
                    traces.AppendLine().Append("--- Inner exception stack trace (").Append(inner.GetType().FullName).AppendLine(") ---").Append(trace);
                }

                AppendInner(inner, messages, traces);
            }
        }
    }

    private sealed class MaskedFailureException(MaskedText text, Exception original) : Exception(text.Message), IMaskedFailure
    {
        public Exception Original => original;

        public override string StackTrace => text.StackTrace;

        public override string ToString()
        {
            return text.Full;
        }
    }

    private sealed class MaskedAssertionException(MaskedText text, Exception original) : Exception(text.Message), IMaskedFailure
    {
        public Exception Original => original;

        public override string StackTrace => text.StackTrace;

        public override string ToString()
        {
            return text.Full;
        }
    }

    private sealed class MaskedTimeoutException(MaskedText text, Exception original) : System.TimeoutException(text.Message), IMaskedFailure
    {
        public Exception Original => original;

        public override string StackTrace => text.StackTrace;

        public override string ToString()
        {
            return text.Full;
        }
    }

    private sealed class MaskedCanceledException(MaskedText text, OperationCanceledException original) : OperationCanceledException(text.Message, original.CancellationToken), IMaskedFailure
    {
        public Exception Original => original;

        public override string StackTrace => text.StackTrace;

        public override string ToString()
        {
            return text.Full;
        }
    }
}
