namespace _42.Crumble;

/// <summary>A file as the listing of its folder has it.</summary>
internal readonly record struct FileEntry(string Name, DateTime LastWriteTimeUtc, long Length);
