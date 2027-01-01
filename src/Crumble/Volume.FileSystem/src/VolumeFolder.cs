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
        var path = GetRoot();
        var expected = Combine(path, name);

        // Windows has more names for a file than the one it was created with, such as LONGFI~1.TXT
        if (!string.Equals(fileSystem.Path.GetFullPath(expected), expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"The path '{name}' is another name of '{fileSystem.Path.GetFullPath(expected)}'.", nameof(name));
        }

        foreach (var part in name.Split('/'))
        {
            path = fileSystem.Path.Join(path, part);

            if (fileSystem.FileInfo.New(path).LinkTarget is not null)
            {
                throw new ArgumentException($"The path '{name}' goes through the link '{part}', which can lead out of the volume.", nameof(name));
            }
        }

        return fileSystem.FileInfo.New(path);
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

    /// <summary>Makes sure that the folder has something in it. An empty one can be the place of a disk that is not mounted.</summary>
    /// <exception cref="DirectoryNotFoundException">It is empty, or it does not exist.</exception>
    public void CheckContent()
    {
        Check();

        if (!fileSystem.Directory.EnumerateFileSystemEntries(GetRoot()).Any())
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

    /// <summary>Lists the folder of the volume and the folders below it, as far as they can have names with these prefixes.</summary>
    /// <remarks>
    /// It goes down by the names that the listings have, and never opens the folder of a prefix directly. So upper and lower
    /// case make a difference on each system, and a prefix leads neither through a link nor out of the volume.
    /// </remarks>
    /// <returns>A listing for each folder. Only the one of the volume itself cannot have a problem: it is an exception.</returns>
    public IEnumerable<FolderListing> Walk(IReadOnlyCollection<string> prefixes)
    {
        var left = new Stack<string>([string.Empty]);

        while (left.TryPop(out var path))
        {
            var listing = List(path, prefixes);

            foreach (var child in listing.Folders.Where(child => prefixes.Any(prefix => child.StartsWith(prefix, StringComparison.Ordinal) || prefix.StartsWith(child, StringComparison.Ordinal))))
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
        if (path.Length == 0)
        {
            Check();
        }

        var files = new List<FileEntry>();
        var folders = new List<string>();
        var refused = new List<string>();
        var isEmpty = true;

        foreach (var entry in fileSystem.DirectoryInfo.New(Combine(GetRoot(), path)).EnumerateFileSystemInfos())
        {
            isEmpty = false;
            var name = path + entry.Name;
            var isWanted = prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal) || (entry is IDirectoryInfo && prefix.StartsWith(name + '/', StringComparison.Ordinal)));

            // the name comes first: .NET cannot read anything of a file whose name it cannot write
            if (!FileStorage.IsName(entry.Name))
            {
                if (isWanted && !FileStorage.IsPartial(entry.Name))
                {
                    refused.Add(name);
                }
            }
            else if (entry is IDirectoryInfo)
            {
                if (!IsLink(entry))
                {
                    folders.Add(name + '/');
                }
            }
            else if (isWanted && !IsLink(entry) && ReadFile((IFileInfo)entry) is { } file)
            {
                files.Add(file);
            }
        }

        return new FolderListing(path, [.. files], [.. folders]) { IsEmpty = isEmpty, Refused = [.. refused] };
    }

    private static FileEntry? ReadFile(IFileInfo file)
    {
        try
        {
            return new FileEntry(file.Name, file.LastWriteTimeUtc, file.Length);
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

    private string GetRoot() => fileSystem.Path.GetFullPath(folder);

    private string Combine(string root, string name) => fileSystem.Path.Join(root, name.Replace('/', fileSystem.Path.DirectorySeparatorChar));
}
