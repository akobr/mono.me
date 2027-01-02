using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>The folder of a volume in memory, with the problems that a real one can have. Paths are the ones of the volume.</summary>
internal sealed class TestFolder : MockFileSystem
{
    private readonly FakeTimeProvider _clock;
    private readonly HashSet<string> _denied = [];
    private readonly HashSet<string> _closed = [];
    private readonly Dictionary<string, Exception> _dead = [];

    public TestFolder(FakeTimeProvider clock)
    {
        _clock = clock;
        Root = Path.GetFullPath("/data/documents");
        MockTime(() => clock.GetUtcNow().UtcDateTime);
        AddDirectory(Root);

        var folders = new Mock<IDirectoryInfoFactory>();
        folders.Setup(static it => it.New(It.IsAny<string>())).Returns((string path) => CreateInfo(path));

        var names = new Mock<IDirectory>();
        names.Setup(static it => it.Exists(It.IsAny<string>())).Returns((string path) => Directory.Exists(path));
        names.Setup(static it => it.EnumerateFileSystemEntries(It.IsAny<string>())).Returns((string path) => ListNames(path));
        names.Setup(static it => it.EnumerateDirectories(It.IsAny<string>())).Returns((string path) => ListFolders(path));

        var files = new Mock<IFile>();
        files.Setup(static it => it.GetAttributes(It.IsAny<string>())).Returns((string path) =>
        {
            CheckEntry(GetName(path));
            return File.GetAttributes(path);
        });

        var streams = new Mock<IFileStreamFactory>();
        streams
            .Setup(static it => it.New(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>(), It.IsAny<int>(), It.IsAny<bool>()))
            .Returns((string path, FileMode mode, FileAccess access, FileShare share, int size, bool isAsync) =>
            {
                CheckRights(GetName(path).TrimEnd('/'));
                return FileStream.New(path, mode, access, share, size, isAsync);
            });

        View = Mock.Of<IFileSystem>(it =>
            it.Path == Path && it.File == files.Object && it.FileInfo == FileInfo && it.FileStream == streams.Object && it.Directory == names.Object && it.DirectoryInfo == folders.Object);
    }

    /// <summary>Gets the full path of the folder.</summary>
    public string Root { get; }

    /// <summary>Gets the listings of folders, in their order. The folder of the volume itself is an empty text.</summary>
    public List<string> Listings { get; } = [];

    /// <summary>Gets or sets what happens when a listing of a folder has begun, and before it has the values of the files.</summary>
    public Action<string> DuringListing { get; set; } = static _ => { };

    /// <summary>Gets or sets what happens when a folder was listed, and before anybody looks at the result.</summary>
    public Action<string> AfterListing { get; set; } = static _ => { };

    /// <summary>Gets the files as the polling sees them, with the problems.</summary>
    public IFileSystem View { get; }

    /// <summary>A program writes a file, which has the present time then.</summary>
    public void Write(string path, string content = "content") => Put(path, _clock.GetUtcNow().UtcDateTime, content);

    /// <summary>A file comes into the folder with the time that it had before, as a file that is moved.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="age">How long ago its last write was.</param>
    /// <param name="content">What the file has.</param>
    public void MoveIn(string path, TimeSpan age, string content = "content") => Put(path, (_clock.GetUtcNow() - age).UtcDateTime, content);

    public void Delete(string path)
    {
        if (path.EndsWith('/'))
        {
            Directory.Delete(GetPath(path), recursive: true);
        }
        else
        {
            File.Delete(GetPath(path));
        }
    }

    public void Rename(string path, string other)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(GetPath(other))!);

        if (path.EndsWith('/'))
        {
            Directory.Move(GetPath(path), GetPath(other));
        }
        else
        {
            File.Move(GetPath(path), GetPath(other), overwrite: true);
        }
    }

    public void CreateFolder(string path, bool isLink)
    {
        if (isLink)
        {
            Directory.CreateSymbolicLink(GetPath(path), Path.GetFullPath("/other"));
        }
        else
        {
            Directory.CreateDirectory(GetPath(path));
        }
    }

    /// <summary>The disk of the volume is not there: either its folder is left, or not even that.</summary>
    /// <returns>A call that brings the disk back with its files.</returns>
    public Action Unmount(bool keepsFolder = true)
    {
        var disk = Path.GetFullPath("/unmounted");
        Directory.Move(Root, disk);

        if (keepsFolder)
        {
            Directory.CreateDirectory(Root);
        }

        return () =>
        {
            if (keepsFolder)
            {
                Directory.Delete(Root);
            }

            Directory.Move(disk, Root);
        };
    }

    /// <summary>Another program has the file open and shares it with nobody.</summary>
    public void Lock(string path, bool isLocked = true)
    {
        if (File.Exists(GetPath(path)))
        {
            GetFile(GetPath(path)).AllowedFileShare = isLocked ? FileShare.None : FileShare.ReadWrite | FileShare.Delete;
        }
    }

    /// <summary>The application has no right to list the folder, or to read the file.</summary>
    public void Deny(string path, bool isDenied = true)
    {
        _ = isDenied ? _denied.Add(path) : _denied.Remove(path);
    }

    /// <summary>The application may list the folder on Linux, but not enter it. So it gets only the names of what is there.</summary>
    public void Close(string path) => _closed.Add(path);

    /// <summary>The folder is the place of a mount whose server is gone, or that only another user may open. So only its name can be read.</summary>
    public void Kill(string path, bool isForeign = false)
    {
        _dead[path] = isForeign ? new UnauthorizedAccessException($"Access to the path '{path}' is denied.") : new IOException("Transport endpoint is not connected");
    }

    public void Revive(string path) => _dead.Remove(path);

    private void Put(string path, DateTime lastWriteTimeUtc, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(GetPath(path))!);
        AddFile(GetPath(path), new MockFileData(content) { LastWriteTime = lastWriteTimeUtc });
    }

    private string GetPath(string path) => Path.Join(Root, path.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Gets the path of a folder in the volume, as the listings have it.</summary>
    private string GetName(string fullPath)
    {
        var path = fullPath[Root.Length..].Trim(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '/');
        return path.Length == 0 ? path : path + "/";
    }

    private IDirectoryInfo CreateInfo(string fullPath)
    {
        var path = GetName(fullPath);
        var folder = new Mock<IDirectoryInfo>();
        folder.Setup(static it => it.EnumerateFileSystemInfos()).Returns(() => ListEntries(fullPath));
        folder.Setup(static it => it.EnumerateFiles()).Returns(() => ListFiles(fullPath));

        return folder.Object;
    }

    /// <summary>Lists a folder as .NET does, which throws when it gets to the place of a mount that is dead.</summary>
    private IEnumerable<IFileSystemInfo> ListEntries(string fullPath)
    {
        var path = GetName(fullPath);
        Listings.Add(path);
        CheckEntry(path);
        CheckRights(path);
        CheckMount(path);

        var entries = DirectoryInfo.New(fullPath).EnumerateFileSystemInfos().ToArray();
        DuringListing(path);

        foreach (var entry in entries)
        {
            CheckEntry($"{path}{entry.Name}/");
            CheckMount($"{path}{entry.Name}/");

            // the values are read one by one, as on Linux
            entry.Refresh();
            yield return entry;
        }

        AfterListing(path);
    }

    private IEnumerable<IFileInfo> ListFiles(string fullPath)
    {
        var path = GetName(fullPath);
        CheckRights(path);
        CheckMount(path);

        foreach (var file in DirectoryInfo.New(fullPath).EnumerateFiles().ToArray())
        {
            CheckEntry($"{path}{file.Name}/");
            yield return file;
        }

        AfterListing(path);
    }

    private void CheckMount(string path)
    {
        if (_dead.TryGetValue(path, out var problem))
        {
            throw problem;
        }
    }

    private void CheckRights(string path)
    {
        if (_denied.Contains(path))
        {
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }
    }

    private void CheckEntry(string path)
    {
        if (_closed.Any(folder => path.Length > folder.Length && path.StartsWith(folder, StringComparison.Ordinal)))
        {
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }
    }

    private IEnumerable<string> ListNames(string fullPath)
    {
        CheckRights(GetName(fullPath));
        CheckMount(GetName(fullPath));
        return Directory.EnumerateFileSystemEntries(fullPath);
    }

    /// <summary>Lists the folders in a folder, which comes after the files in it when they are listed apart.</summary>
    private string[] ListFolders(string fullPath)
    {
        string[] folders = [.. Directory.EnumerateDirectories(fullPath)];
        AfterListing(GetName(fullPath));
        return folders;
    }
}
