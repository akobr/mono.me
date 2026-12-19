namespace _42.Testing.UI.Automation;

// A file of a recording store: its path ('/'-separated, relative to the store's root), its size in bytes and when it was
// written.
public sealed record StoredFile(string Path, long Size, DateTimeOffset LastModified);
