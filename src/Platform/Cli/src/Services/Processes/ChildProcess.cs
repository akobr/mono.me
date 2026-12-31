using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace _42.Platform.Cli.Services.Processes;

// The process of sform run: it has the standard streams, the folder and the terminal of sform, and sform only waits for
// it. A signal never ends sform before its child, whose exit code it returns; on Windows the child ends with an sform that
// is ended from outside.
internal sealed class ChildProcess : IDisposable
{
    private readonly Process _process;
    private readonly List<PosixSignalRegistration> _signals = [];
    private readonly Lock _lock = new();
    private readonly List<int> _early = [];
    private KillOnCloseJob? _job;
    private bool _isStarted;
    private bool _isDisposed;

    private ChildProcess(Process process)
    {
        _process = process;
    }

    // Throws a Win32Exception when the program cannot be started.
    public static ChildProcess Start(ProcessStartInfo command)
    {
        command.UseShellExecute = false;
        var child = new ChildProcess(new Process { StartInfo = command });

        try
        {
            // Before the start, so that no signal ends sform and leaves the child alone.
            child.HandleSignals();

            // A terminal that is closed meanwhile waits for the job, which then ends the child with sform.
            lock (child._lock)
            {
                child._process.Start();
                child._job = OperatingSystem.IsWindows() ? KillOnCloseJob.TryHold(child._process) : null;
            }

            child.SendEarlySignals();
            return child;
        }
        catch
        {
            child.Dispose();
            throw;
        }
    }

    // The exit code as the system gives it: on Linux and macOS 128 and the number of the signal that ended the process.
    public async Task<int> WaitAsync()
    {
        await _process.WaitForExitAsync();
        return _process.ExitCode;
    }

    // Ends no process: what the child left running goes on, as without sform.
    public void Dispose()
    {
        // A handler may still run when its registration is gone, and must not ask for a process that is gone too.
        lock (_lock)
        {
            _isDisposed = true;
            ReleaseJob();
        }

        foreach (var signal in _signals)
        {
            signal.Dispose();
        }

        _process.Dispose();
    }

    // Ctrl+C and Ctrl+Break (Ctrl+\) reach every process of the terminal, the child too, so sform only outlives them; sent
    // twice, they would end a program that takes the second one as "now". A signal that came from no terminal, and SIGTERM
    // and SIGHUP, which a container or a supervisor sends to sform alone, go on to the child. On Windows, SIGHUP is a closed
    // terminal: Windows tells the child too and then ends sform, whose job must not end what has no part in the terminal,
    // such as a browser that the child has opened. A child that is only starting is not in the terminal yet, so nobody tells
    // it, and the job is what ends it.
    private void HandleSignals()
    {
        var isInTerminal = !Console.IsInputRedirected || !Console.IsOutputRedirected || !Console.IsErrorRedirected;

        Handle(PosixSignal.SIGINT, NativeMethods.SIGINT, isForwarded: !isInTerminal);
        Handle(PosixSignal.SIGQUIT, NativeMethods.SIGQUIT, isForwarded: !isInTerminal);

        if (!OperatingSystem.IsWindows())
        {
            Handle(PosixSignal.SIGTERM, NativeMethods.SIGTERM, isForwarded: true);
            Handle(PosixSignal.SIGHUP, NativeMethods.SIGHUP, isForwarded: true);
        }
        else
        {
            _signals.Add(PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ =>
            {
                lock (_lock)
                {
                    if (_isStarted)
                    {
                        ReleaseJob();
                    }
                }
            }));
        }
    }

    private void ReleaseJob()
    {
        if (OperatingSystem.IsWindows())
        {
            _job?.Dispose();
        }
    }

    private void Handle(PosixSignal signal, int number, bool isForwarded)
    {
        _signals.Add(PosixSignalRegistration.Create(signal, context =>
        {
            context.Cancel = true;

            lock (_lock)
            {
                if (!_isStarted)
                {
                    _early.Add(number);
                }
                else if (isForwarded && !_isDisposed)
                {
                    Send(number);
                }
            }
        }));
    }

    // A signal that came while the child started has not reached it, whoever sent it.
    private void SendEarlySignals()
    {
        lock (_lock)
        {
            _isStarted = true;
            _early.ForEach(Send);
        }
    }

    private void Send(int signal)
    {
        if (!OperatingSystem.IsWindows() && !_process.HasExited)
        {
            _ = NativeMethods.Kill(_process.Id, signal);
        }
    }

    private static class NativeMethods
    {
        // The same numbers on Linux and macOS.
        public const int SIGHUP = 1;
        public const int SIGINT = 2;
        public const int SIGQUIT = 3;
        public const int SIGTERM = 15;

        [DllImport("libc", EntryPoint = "kill")]
        public static extern int Kill(int processId, int signal);
    }
}
