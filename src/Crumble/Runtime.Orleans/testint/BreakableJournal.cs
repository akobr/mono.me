namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A journal that records nothing. In a crumb whose context has the flag <see cref="BrokenFlag"/> it fails, and only
/// after it has returned its task, as storage does.
/// </summary>
public sealed class BreakableJournal : IJournalClient
{
    public const string BrokenFlag = "broken-journal";
    public const string Message = "This journal is broken.";

    public Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context) => RecordAsync(context);

    public Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context) => RecordAsync(context);

    private static async Task RecordAsync(ICrumbInnerExecutionContext context)
    {
        await Task.Yield();

        if (context.ExecutionContext.Flags.Contains(BrokenFlag))
        {
            throw new InvalidOperationException(Message);
        }
    }
}
