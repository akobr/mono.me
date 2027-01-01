using System.IO.Abstractions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace _42.Crumble.Volume.FileSystem.IntegrationTests;

/// <summary>Takes the right to read a folder away for the time of a test.</summary>
internal sealed class FolderRights : IDisposable
{
    private readonly Action _restore;

    private FolderRights(Action restore)
    {
        _restore = restore;
    }

    /// <summary>
    /// Whether the rights of a folder hold for the user of the tests. They do not for root, and neither for an administrator of
    /// Windows who has the privilege to back up files, as on the machines of GitHub.
    /// </summary>
    public static bool AreChecked(TemporaryFolder temporary)
    {
        var directory = temporary.FileSystem.Directory;
        var probe = temporary.FileSystem.Path.Join(temporary.Outside, "probe");
        directory.CreateDirectory(probe);

        try
        {
            using (Deny(temporary, probe))
            {
                directory.GetFiles(probe);
                return false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        finally
        {
            directory.Delete(probe);
        }
    }

    public static IDisposable Deny(TemporaryFolder temporary, string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return DenyOnWindows(folder);
        }

        return DenyOnUnix(temporary.FileSystem, folder);
    }

    public void Dispose() => _restore();

    [UnsupportedOSPlatform("windows")]
    private static FolderRights DenyOnUnix(IFileSystem fileSystem, string folder)
    {
        var before = fileSystem.File.GetUnixFileMode(folder);
        fileSystem.File.SetUnixFileMode(folder, UnixFileMode.None);
        return new FolderRights(Restore);

        [UnsupportedOSPlatform("windows")]
        void Restore() => fileSystem.File.SetUnixFileMode(folder, before);
    }

    // IFileSystem does not know the rights of Windows
    [SupportedOSPlatform("windows")]
    private static FolderRights DenyOnWindows(string folder)
    {
        var directory = new DirectoryInfo(folder);
        var rule = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!,
            FileSystemRights.Read | FileSystemRights.ListDirectory,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Deny);
        var access = directory.GetAccessControl();
        access.AddAccessRule(rule);
        directory.SetAccessControl(access);

        return new FolderRights(() =>
        {
            access.RemoveAccessRule(rule);
            directory.SetAccessControl(access);
        });
    }
}
