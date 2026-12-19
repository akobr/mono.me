namespace _42.Testing.UI.Automation;

// What RecordingStoreSets.WriteAsync did with a set: its base name, the paths in the store of its files (those written
// and those there already, in the order of RecordingSetFiles), whether the whole set was there already (its video was,
// so nothing was written), and the error that stopped it (the files before it are listed).
public sealed record RecordingSetWrite(string BaseName, IReadOnlyList<string> Files, bool AlreadyStored, string? Error = null);
