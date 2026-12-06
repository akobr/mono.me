namespace _42.Platform.Storyteller.Configuring;

// How a configuration write batch ended: committed, lost to a concurrent writer, or above the request size limit (only
// when the caller has a fallback for it).
internal enum BatchWriteOutcome
{
    Committed = 0,
    Concurrent,
    TooLarge,
}
