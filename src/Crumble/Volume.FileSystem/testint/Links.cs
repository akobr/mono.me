using System.Diagnostics;
using System.IO.Abstractions;
using Shouldly;

namespace _42.Crumble.Volume.FileSystem.IntegrationTests;

/// <summary>Creates a link to a folder, which an account without more rights can do on each system.</summary>
internal static class Links
{
    /// <remarks>Windows wants a right for a symbolic link, but not for a junction.</remarks>
    public static void CreateFolderLink(this IFileSystem fileSystem, string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Run("cmd.exe", "/c", "mklink", "/J", link, target);
        }
        else
        {
            fileSystem.Directory.CreateSymbolicLink(link, target);
        }

        fileSystem.DirectoryInfo.New(link).LinkTarget.ShouldNotBeNull();
    }

    public static void Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true }).ShouldNotBeNull();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
    }
}
