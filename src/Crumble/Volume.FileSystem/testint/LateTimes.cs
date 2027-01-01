using System.ComponentModel;
using System.IO.Abstractions;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Shouldly;

namespace _42.Crumble.Volume.FileSystem.IntegrationTests;

/// <summary>Gives a file a time that .NET has no value for, as a damaged archive can do.</summary>
internal static partial class LateTimes
{
    /// <summary>Gets a place that keeps such a time. The usual file systems of Linux have an earlier end, but not the one in memory.</summary>
    public static string? Root => OperatingSystem.IsWindows() ? null : "/dev/shm";

    public static void SetLateTime(this IFileSystem fileSystem, string file)
    {
        if (OperatingSystem.IsWindows())
        {
            SetLastWriteTime(file, DateTime.MaxValue.ToFileTimeUtc() + TimeSpan.TicksPerDay);
        }
        else
        {
            Links.Run("touch", "-d", "@300000000000", file);
        }

        Should.Throw<ArgumentOutOfRangeException>(() => fileSystem.File.GetLastWriteTimeUtc(file));
    }

    // the files of IFileSystem do not give their handle away
    [SupportedOSPlatform("windows")]
    private static void SetLastWriteTime(string file, long time)
    {
        using var handle = File.OpenHandle(file, access: FileAccess.Write);

        if (!SetFileTime(handle, 0, 0, in time))
        {
            throw new Win32Exception();
        }
    }

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileTime(SafeFileHandle file, nint creationTime, nint lastAccessTime, in long lastWriteTime);
}
