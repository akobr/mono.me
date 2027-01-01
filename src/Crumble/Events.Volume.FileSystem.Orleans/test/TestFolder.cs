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
    private readonly HashSet<string> _dead = [];

    public TestFolder(FakeTimeProvider clock)
    {
        _clock = clock;
        Root = Path.GetFullPath("/data/documents");
        MockTime(() => clock.GetUtcNow().UtcDateTime);
        AddDirectory(Root);

        var folders = new Mock<IDirectoryInfoFactory>();
        folders.Setup(static it => it.New(It.IsAny<string>())).Returns((string path) => CreateInfo(path));
        DirectoryInfo = folders.Object;
    }

    /// <summary>Gets the full path of the folder.</summary>
    public string Root { get; }

    /// <summary>Gets the listings of folders, in their order. The folder of the volume itself is an empty text.</summary>
    public List<string> Listings { get; } = [];

    /// <summary>Gets or sets what happens when a folder was listed, and before anybody looks at the result.</summary>
    public Action<string> AfterListing { get; set; } = static _ => { };

    public override IDirectoryInfoFactory DirectoryInfo { get; }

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

    /// <summary>The application has no right to list the folder.</summary>
    public void Deny(string path, bool isDenied = true)
    {
        _ = isDenied ? _denied.Add(path) : _denied.Remove(path);
    }

    /// <summary>The folder is the place of a mount whose server is gone: nothing can be read of it, also not by the one above it.</summary>
    public void Kill(string path, bool isDead = true)
    {
        _ = isDead ? _dead.Add(path) : _dead.Remove(path);
    }

    private static IFileSystemInfo CreateDeadEntry(string name)
    {
        var entry = new Mock<IDirectoryInfo>();
        entry.Setup(static it => it.Name).Returns(name);
        entry.Setup(static it => it.Attributes).Throws(static () => new IOException("Transport endpoint is not connected"));
        return entry.Object;
    }

    private void Put(string path, DateTime lastWriteTimeUtc, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(GetPath(path))!);
        AddFile(GetPath(path), new MockFileData(content) { LastWriteTime = lastWriteTimeUtc });
    }

    private string GetPath(string path) => Path.Join(Root, path.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));

    private IDirectoryInfo CreateInfo(string fullPath)
    {
        var path = fullPath[Root.Length..].Trim(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '/');
        path = path.Length == 0 ? path : path + "/";

        var folder = new Mock<IDirectoryInfo>();
        folder.Setup(static it => it.EnumerateFileSystemInfos()).Returns(() =>
        {
            Listings.Add(path);

            if (_denied.Contains(path))
            {
                throw new UnauthorizedAccessException($"Access to the path '{fullPath}' is denied.");
            }

            if (_dead.Contains(path))
            {
                throw new IOException("Transport endpoint is not connected");
            }

            var entries = base.DirectoryInfo.New(fullPath).EnumerateFileSystemInfos().ToArray();

            // the values of a listing are the ones of its time
            Array.ForEach(entries, static entry => _ = entry.LastWriteTimeUtc);
            AfterListing(path);
            return entries.Select(entry => _dead.Contains($"{path}{entry.Name}/") ? CreateDeadEntry(entry.Name) : entry);
        });

        return folder.Object;
    }
}
