using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;

namespace _42.Platform.Cli.Services.Processes;

public sealed class CommandLauncher : ICommandLauncher
{
    private readonly IFileSystem _fileSystem;
    private readonly CommandLocator _locator;

    public CommandLauncher(IFileSystem fileSystem)
        : this(fileSystem, new CommandLocator(fileSystem, Environment.GetEnvironmentVariable))
    {
    }

    internal CommandLauncher(IFileSystem fileSystem, CommandLocator locator)
    {
        _fileSystem = fileSystem;
        _locator = locator;
    }

    public ProcessStartInfo? Pending { get; private set; }

    public bool TryPrepare(
        string program,
        IReadOnlyList<string> arguments,
        [NotNullWhen(true)] out ProcessStartInfo? command,
        [NotNullWhen(false)] out string? problem)
    {
        command = null;
        problem = null;

        if (_locator.Find(program) is not { } path)
        {
            problem = program.AsSpan().IndexOfAny('/', '\\') >= 0
                ? $"There is no program '{program}' that can be started."
                : $"'{program}' is no program on the PATH. A command of a shell needs its shell: sh -c \"...\", or cmd /c \"...\" on Windows.";
            return false;
        }

        if (!BatchCommandLine.IsBatchFile(path) || !OperatingSystem.IsWindows())
        {
            command = new ProcessStartInfo(path, arguments);
            return true;
        }

        if (!BatchCommandLine.CanCarry(arguments))
        {
            problem = $"'{path}' is a batch file, and Windows cannot pass an argument with a line break to one.";
            return false;
        }

        // The full path, as cmd.exe of the current folder or of PATH could be another program.
        command = new ProcessStartInfo(_fileSystem.Path.Combine(Environment.SystemDirectory, "cmd.exe"), BatchCommandLine.Build(path, arguments));
        return true;
    }

    public void Launch(ProcessStartInfo command)
    {
        Pending = command;
    }
}
