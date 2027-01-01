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

    /// <summary>Gets a value indicating whether the tests run as a user whom the rights hold for. They do not for root.</summary>
    public static bool AreChecked => OperatingSystem.IsWindows() || Environment.UserName != "root";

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
