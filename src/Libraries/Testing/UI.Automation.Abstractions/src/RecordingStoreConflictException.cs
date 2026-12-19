namespace _42.Testing.UI.Automation;

// A recording store has the path already: a file of a store is never overwritten (a folder creates it with
// FileMode.CreateNew, a blob is put with If-None-Match: *).
public sealed class RecordingStoreConflictException : Exception
{
    public RecordingStoreConflictException(string path, Exception? innerException = null)
        : base($"The recording store has {path} already; a file of a store is never overwritten.", innerException)
    {
        ArgumentNullException.ThrowIfNull(path);
        Path = path;
    }

    public string Path { get; }
}
