using _42.Platform.Storyteller.Sdk.Configuring;

namespace _42.Platform.Storyteller.Sdk.Hosting.Informer;

// Whether the poll after this one should come sooner: some read of the poll failed for a reason that may be over soon, a
// list, a single annotation or a document that the consumer of its batch read. It schedules only; what a failure means for
// the changes, the status and what is held is decided where it is caught. Thread-safe, as the reads of a poll run at once.
internal sealed class PollFailures
{
    private volatile bool _hasTransient;

    public bool HasTransient => _hasTransient;

    public void Add(StorytellerConfigurationException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsTransient)
        {
            _hasTransient = true;
        }
    }
}
