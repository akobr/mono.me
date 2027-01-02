using System.IO.Abstractions;

namespace _42.Crumble.Volume.FileSystem.IntegrationTests;

/// <summary>A folder for one test on the real file system, and one next to it that the volume must never show.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    private readonly string _root;

    /// <param name="parent">Where it is, or <see langword="null"/> for the usual place.</param>
    public TemporaryFolder(string? parent = null)
    {
        _root = FileSystem.Path.Join(parent ?? FileSystem.Path.GetTempPath(), $"42-crumble-{Guid.NewGuid():N}");
        Volume = FileSystem.Path.Join(_root, "volume");
        Outside = FileSystem.Path.Join(_root, "outside");
        FileSystem.Directory.CreateDirectory(Volume);
        FileSystem.Directory.CreateDirectory(Outside);
    }

    public IFileSystem FileSystem { get; } = new System.IO.Abstractions.FileSystem();

    public string Volume { get; }

    public string Outside { get; }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            // .NET cannot delete a file or a folder whose name it cannot write
            Links.Run("rm", "-rf", _root);
            return;
        }

        DeleteLinks(FileSystem.DirectoryInfo.New(_root));
        FileSystem.Directory.Delete(_root, recursive: true);
    }

    /// <summary>.NET cannot delete a folder together with a junction in it, and it lists what is behind one.</summary>
    private static void DeleteLinks(IDirectoryInfo parent)
    {
        foreach (var folder in parent.GetDirectories())
        {
            if (folder.LinkTarget is null)
            {
                DeleteLinks(folder);
            }
            else
            {
                folder.Delete();
            }
        }
    }
}
