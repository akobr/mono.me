using System.IO.Abstractions;

namespace _42.Crumble;

/// <summary>
/// The folder of a volume. It turns the names of entities into files and back, and no name leads out of the folder. Its
/// methods block the thread.
/// </summary>
internal sealed class VolumeFolder(IFileSystem fileSystem, string folder)
{
    /// <summary>Gets a file by its name in the volume. It does not have to be there.</summary>
    /// <param name="name">The parts of the path with <c>/</c> between them.</param>
    /// <exception cref="ArgumentException">A part of the name is refused, or it is a link.</exception>
    public IFileInfo GetFile(string name)
    {
        if (!FileStorage.IsPath(name))
        {
            throw CreateRefusal(name);
        }

        // resolved each time: a folder that is mounted later can change what a short name in the path stands for
        var root = GetRoot();
        var expected = Combine(root, name);

        // Windows has more names for a file than the one it was created with, such as LONGFI~1.TXT
        if (!string.Equals(fileSystem.Path.GetFullPath(expected), expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"The path '{name}' is another name of '{fileSystem.Path.GetFullPath(expected)}'.", nameof(name));
        }

        return FindLink(root, name) is { } link
            ? throw new ArgumentException($"The path '{name}' goes through the link '{link}', which can lead out of the volume.", nameof(name))
            : fileSystem.FileInfo.New(expected);
    }

    /// <summary>Opens a file for reading, next to everybody who shares it.</summary>
    /// <exception cref="FileNotFoundException">There is no such file, or it is a folder.</exception>
    public Stream Open(IFileInfo file)
    {
        // Except on Windows a pipe looks like an empty file, and opening it waits until somebody writes into it. The length
        // also tells a folder from a file. "Exists" would be false for a file that may not be read, too.
        return file.Length == 0 && !OperatingSystem.IsWindows()
            ? new MemoryStream([], writable: false)
            : fileSystem.FileStream.New(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, useAsync: true);
    }

    /// <summary>Makes sure that the folder is there, before a file counts as missing or a folder is created.</summary>
    /// <exception cref="DirectoryNotFoundException">It is not.</exception>
    public void Check()
    {
        if (!fileSystem.Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"The folder '{folder}' of the volume does not exist, or the application may not open it.");
        }
    }

    /// <summary>Gets whether the folder has something in it. An empty one can be the place of a disk that is not mounted.</summary>
    /// <exception cref="DirectoryNotFoundException">It does not exist.</exception>
    public bool HasContent()
    {
        Check();
        return fileSystem.Directory.EnumerateFileSystemEntries(GetRoot()).Any();
    }

    /// <summary>Makes sure that the folder has something in it.</summary>
    /// <exception cref="DirectoryNotFoundException">It is empty, or it does not exist.</exception>
    public void CheckContent()
    {
        if (!HasContent())
        {
            throw new DirectoryNotFoundException($"The folder '{folder}' of the volume has nothing in it any more.");
        }
    }

    /// <summary>Gets a file that a listing had, with the time and the length that it has now.</summary>
    /// <exception cref="FileNotFoundException">Somebody has replaced it by a link.</exception>
    public IFileInfo GetListedFile(string name)
    {
        var file = fileSystem.FileInfo.New(Combine(GetRoot(), name));
        return IsLink(file) ? throw new FileNotFoundException($"The file '{name}' is a link.", name) : file;
    }

    /// <summary>
    /// Gets when a file was written, or the last time of .NET for one that .NET has no value for. Some file systems keep a
    /// time after the year 9999, and one file with it must not stop a whole listing.
    /// </summary>
    public static DateTime GetLastWriteTime(IFileInfo file)
    {
        try
        {
            return file.LastWriteTimeUtc;
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        }
    }

    /// <summary>Lists the folder of the volume and the folders below it, as far as they can have names with these prefixes.</summary>
    /// <remarks>
    /// It goes down by the names that the listings have, and never opens the folder of a prefix directly. So upper and lower
    /// case make a difference on each system, and a prefix leads neither through a link nor out of the volume.
    /// </remarks>
    /// <returns>
    /// A listing for each folder, which is empty for a link. Only the one of the volume itself cannot have a problem: it is an
    /// exception.
    /// </returns>
    public IEnumerable<FolderListing> Walk(IReadOnlyCollection<string> prefixes)
    {
        var left = new Stack<string>([string.Empty]);

        while (left.TryPop(out var path))
        {
            var listing = List(path, prefixes);

            foreach (var child in listing.Folders.Where(child => prefixes.Any(prefix => IsNeeded(child, prefix))))
            {
                left.Push(child);
            }

            yield return listing;
        }
    }

    private FolderListing List(string path, IReadOnlyCollection<string> prefixes)
    {
        try
        {
            return ListFolder(path, prefixes);
        }
        catch (Exception exception) when (path.Length > 0 && exception is IOException or UnauthorizedAccessException)
        {
            return new FolderListing(path, [], []) { Problem = exception };
        }
    }

    /// <remarks>The whole folder at once: a listing that stays open can miss a file that is replaced in the meantime.</remarks>
    private FolderListing ListFolder(string path, IReadOnlyCollection<string> prefixes)
    {
        var root = GetRoot();

        if (path.Length == 0)
        {
            Check();
        }
        else if (FindLink(root, path.TrimEnd('/')) is not null)
        {
            // Looked at only now, and not when the folder above was listed: that can be long ago, when crumbs work on the
            // files in between.
            return new FolderListing(path, [], []);
        }

        var listing = ReadFolder(Combine(root, path), path, prefixes);

        // A disk that goes away during the listing takes its files along, and they must not look like deleted ones.
        if (path.Length == 0)
        {
            return listing.IsEmpty || HasContent() ? listing : new FolderListing(path, [], []) { IsEmpty = true, IsEmptied = true };
        }

        if (listing.Lost.Length > 0)
        {
            CheckContent();
        }

        return listing;
    }

    private FolderListing ReadFolder(string fullPath, string path, IReadOnlyCollection<string> prefixes)
    {
        var directory = fileSystem.DirectoryInfo.New(fullPath);

        try
        {
            // Files and folders at once: a disk that is mounted between two listings would have folders and no files.
            return ReadEntries(path, prefixes, directory.EnumerateFileSystemInfos().Select(static entry => (entry.Name, entry as IFileInfo)));
        }
        catch (Exception exception) when (exception is IOException || (exception is UnauthorizedAccessException && MayEnter(fullPath)))
        {
            // .NET throws in the middle of a listing when one of the folders is the place of a mount that does not answer. With
            // only the names of the folders, such a one has a problem of its own, and only when the walk gets there. The files
            // are read before the folders are opened: with a problem there, nobody would close the second listing.
            return ReadEntries(
                path,
                prefixes,
                directory.EnumerateFiles().Select(static file => (file.Name, (IFileInfo?)file)).ToList()
                    .Concat(fileSystem.Directory.EnumerateDirectories(fullPath).Select(folder => (fileSystem.Path.GetFileName(folder), (IFileInfo?)null))));
        }
    }

    /// <summary>
    /// Whether the application may enter a folder that it may list. If not, it can read nothing but the names there, and the
    /// problem is the folder and not one of its entries.
    /// </summary>
    private bool MayEnter(string fullPath)
    {
        try
        {
            _ = fileSystem.File.GetAttributes(fileSystem.Path.Join(fullPath, FileStorage.CreatePartialName()));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // nobody has a file with this name, but only who may enter the folder is told so
            return exception is FileNotFoundException;
        }
    }

    /// <param name="path">The path of the folder in the volume.</param>
    /// <param name="prefixes">What the walk is for.</param>
    /// <param name="entries">What the folder has. An entry without a file is a folder.</param>
    private static FolderListing ReadEntries(string path, IReadOnlyCollection<string> prefixes, IEnumerable<(string Name, IFileInfo? File)> entries)
    {
        var files = new List<FileEntry>();
        var folders = new List<string>();
        var refused = new List<string>();
        var lost = new List<string>();
        var isEmpty = true;

        foreach (var (name, file) in entries)
        {
            isEmpty = false;
            var entry = file is null ? $"{path}{name}/" : path + name;
            var isNeeded = prefixes.Any(prefix => IsNeeded(entry, prefix));

            // the name comes first: .NET cannot read anything of a file whose name it cannot write
            if (!FileStorage.IsName(name))
            {
                if (isNeeded && !FileStorage.IsPartial(name))
                {
                    refused.Add(path + name);
                }
            }
            else if (file is null)
            {
                folders.Add(entry);
            }
            else if (isNeeded && !IsLink(file))
            {
                if (ReadFile(file) is { } values)
                {
                    files.Add(values);
                }
                else
                {
                    lost.Add(name);
                }
            }
        }

        return new FolderListing(path, [.. files], [.. folders]) { IsEmpty = isEmpty, Lost = [.. lost], Refused = [.. refused] };
    }

    /// <summary>Whether an entry starts with the prefix, or is a folder that leads to it.</summary>
    private static bool IsNeeded(string entry, string prefix)
    {
        return entry.StartsWith(prefix, StringComparison.Ordinal) || (entry.EndsWith('/') && prefix.StartsWith(entry, StringComparison.Ordinal));
    }

    private static FileEntry? ReadFile(IFileInfo file)
    {
        try
        {
            return new FileEntry(file.Name, GetLastWriteTime(file), file.Length);
        }
        catch (FileNotFoundException)
        {
            // it was deleted during the listing
            return null;
        }
    }

    /// <summary>The listing already has the attribute, and each link has it. The target opens the file on Windows.</summary>
    private static bool IsLink(IFileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;

    private static ArgumentException CreateRefusal(string name)
    {
        return new ArgumentException($"The path '{name}' cannot be used in a volume of files. For each of its parts, {FileStorage.NameRule}.", nameof(name));
    }

    /// <summary>Gets the first part of the path that is a link.</summary>
    private string? FindLink(string root, string name)
    {
        var path = root;

        foreach (var part in name.Split('/'))
        {
            path = fileSystem.Path.Join(path, part);

            if (IsLink(fileSystem.FileInfo.New(path)))
            {
                return part;
            }
        }

        return null;
    }

    private string GetRoot() => fileSystem.Path.GetFullPath(folder);

    private string Combine(string root, string name) => fileSystem.Path.Join(root, name.Replace('/', fileSystem.Path.DirectorySeparatorChar));
}
