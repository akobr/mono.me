using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace _42.Platform.Cli.Services.Processes;

// Windows ends no child with its parent, so the app of sform run would go on, and hold its port, when a stop button or the
// npm launcher ends sform. A job object ends every process in it when its last handle closes, which Windows does for an
// sform that is ended. Linux and macOS have nothing like it that .NET could set; there SIGTERM goes on to the child.
[SupportedOSPlatform("windows")]
internal sealed class KillOnCloseJob : IDisposable
{
    // Only sform has the handle: it is not inherited, as it is created without security attributes.
    private readonly SafeFileHandle _handle;

    private KillOnCloseJob(SafeFileHandle handle)
    {
        _handle = handle;
    }

    // The process and what it starts from now on. Null when it has ended already or Windows refuses, and it runs without a
    // job then, as the job is no reason to start nothing.
    public static KillOnCloseJob? TryHold(Process process)
    {
        var handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);

        if (!handle.IsInvalid
            && SetLimits(handle, NativeMethods.KillOnJobClose | NativeMethods.BreakawayOk)
            && NativeMethods.AssignProcessToJobObject(handle, process.SafeHandle))
        {
            return new KillOnCloseJob(handle);
        }

        handle.Dispose();
        return null;
    }

    // Lets the processes go on: a program may leave another one running when it ends. A second call does nothing.
    public void Dispose()
    {
        if (!_handle.IsClosed)
        {
            _ = SetLimits(_handle, NativeMethods.BreakawayOk);
            _handle.Dispose();
        }
    }

    private static bool SetLimits(SafeFileHandle handle, uint flags)
    {
        var limits = new NativeMethods.ExtendedLimits { Basic = new NativeMethods.BasicLimits { LimitFlags = flags } };
        return NativeMethods.SetInformationJobObject(handle, NativeMethods.ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<NativeMethods.ExtendedLimits>());
    }

    private static class NativeMethods
    {
        public const int ExtendedLimitInformation = 9;

        // A process of the job may start one outside it when it asks for that, as it could without the job.
        public const uint BreakawayOk = 0x0800;
        public const uint KillOnJobClose = 0x2000;

        [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass, ref ExtendedLimits information, uint length);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

        // JOBOBJECT_BASIC_LIMIT_INFORMATION
        [StructLayout(LayoutKind.Sequential)]
        public struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        // IO_COUNTERS
        [StructLayout(LayoutKind.Sequential)]
        public struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        [StructLayout(LayoutKind.Sequential)]
        public struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }
    }
}
