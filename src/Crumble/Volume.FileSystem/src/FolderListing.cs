namespace _42.Crumble;

/// <summary>What one folder of a volume has.</summary>
/// <param name="Path">The path of the folder in the volume with a <c>/</c> at its end, or an empty text for the volume itself.</param>
/// <param name="Files">The files that the walk was for. Links, refused names and temporary files are not there.</param>
/// <param name="Folders">The paths of all folders, also of links to one, and of the ones that the walk leaves out.</param>
internal sealed record FolderListing(string Path, FileEntry[] Files, string[] Folders)
{
    /// <summary>Gets a value indicating whether the folder has nothing at all, also nothing that a walk skips.</summary>
    public bool IsEmpty { get; init; }

    /// <summary>Gets a value indicating whether the folder had something when its listing began, and has nothing any more.</summary>
    public bool IsEmptied { get; init; }

    /// <summary>Gets the names of the files that were gone when their times and lengths were read.</summary>
    public string[] Lost { get; init; } = [];

    /// <summary>Gets the paths of the files and folders that the walk was for, but whose names a path cannot have.</summary>
    public string[] Refused { get; init; } = [];

    /// <summary>Gets why the folder could not be read. Nothing is known about it then.</summary>
    public Exception? Problem { get; init; }

    /// <summary>Gets a value indicating whether the folder was there a moment ago, and is not any more.</summary>
    public bool IsGone => Problem is DirectoryNotFoundException or FileNotFoundException;
}
