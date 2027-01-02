using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Triggers;
using Microsoft.Extensions.Hosting;

namespace _42.Monorepo.Cli.Processes;

public sealed class ProcessRunner(IFileSystem fileSystem, IProcessEnvironment processEnvironment, IHostApplicationLifetime lifetime) : IProcessRunner
{
    // What a program ends with after Ctrl+C: a signal elsewhere and in the tools of git, STATUS_CONTROL_C_EXIT on Windows. The
    // signal SIGTERM ends it too, when a pipeline sends it to all processes of a job.
    private const int INTERRUPTED_EXIT_CODE = 130;
    private const int TERMINATED_EXIT_CODE = 143;
    private const int INTERRUPTED_EXIT_CODE_OF_WINDOWS = unchecked((int)0xC000013A);

    public async Task<ProcessResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var stopping = lifetime.ApplicationStopping;
        stopping.ThrowIfCancellationRequested();

        ProcessStartInfo startInfo = new(FindProgram(program) ?? throw new ProcessNotFoundException(program), arguments)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,

            // In the console of this tool, so that Ctrl+C and a closed window end the program too.
            CreateNoWindow = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var (name, value) in environment)
        {
            startInfo.Environment[name] = value;
        }

        using var process = Start(program, startInfo);

        // The host only says that it stops, so the program would go on, and a push would still get through.
        await using var registration = stopping.Register(() => Kill(process));
        process.StandardInput.Close();

        // Both at the same time, because a program waits when nobody reads one of them.
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        ProcessResult result = new(process.ExitCode, await output, await error);

        // The program can see it before the host does.
        if (result.ExitCode is INTERRUPTED_EXIT_CODE or TERMINATED_EXIT_CODE or INTERRUPTED_EXIT_CODE_OF_WINDOWS
            || (stopping.IsCancellationRequested && !result.IsSuccess))
        {
            throw new OperationCanceledException($"'{program}' was stopped.");
        }

        return result;
    }

    private static Process Start(string program, ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo)!;
        }
        catch (Win32Exception exception)
        {
            throw new ProcessNotFoundException(program, exception);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It has ended by itself.
        }
    }

    /// <summary>
    /// Finds the program in the folders of PATH. By a name alone, .NET and Windows take it from the current folder first, and that
    /// one is in the repository.
    /// </summary>
    private string? FindProgram(string program)
    {
        var fileName = OperatingSystem.IsWindows() ? $"{program}.exe" : program;

        return (processEnvironment.GetVariable("PATH") ?? string.Empty)
            .Split(fileSystem.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => folder.Trim('"'))
            .Where(folder => fileSystem.Path.IsPathFullyQualified(folder))
            .Select(folder => fileSystem.Path.Combine(folder, fileName))
            .FirstOrDefault(IsProgram);
    }

    private bool IsProgram(string path)
    {
        const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

        return fileSystem.File.Exists(path)
            && (OperatingSystem.IsWindows() || (fileSystem.File.GetUnixFileMode(path) & execute) != 0);
    }
}
