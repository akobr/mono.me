namespace _42.Platform.Storyteller.Deleting;

// The purge of deleted targets, run by a timer every minute (one instance per deployment, so the budget of
// DeletionOptions.MaxRequestUnitsPerSecond is the deployment's).
public interface IDeletionWorker
{
    // Purges due jobs for at most the slice (DeletionTiming.Slice), saving a checkpoint the next run resumes from.
    // Returns how many jobs it worked on.
    Task<int> RunAsync(TimeSpan slice, CancellationToken cancellationToken = default);
}
