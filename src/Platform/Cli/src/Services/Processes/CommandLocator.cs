using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;

namespace _42.Platform.Cli.Services.Processes;

// The full path of the program that sform run starts. Process.Start alone looks into the folder of sform and the current
// folder before PATH, and on Windows it finds no .cmd file, which is what npm and npx are.
internal sealed class CommandLocator
{
    // What CreateProcess or cmd.exe starts; the other extensions of PATHEXT (.js, .vbs, .py) need their program.
    private static readonly string[] StartableExtensions = [".com", ".exe", ".bat", ".cmd"];

    private readonly IFileSystem _fileSystem;
    private readonly Func<string, string?> _getVariable;
    private readonly bool _isWindows;
    private readonly Func<string, bool> _isExecutable;

    public CommandLocator(IFileSystem fileSystem, Func<string, string?> getVariable)
        : this(fileSystem, getVariable, OperatingSystem.IsWindows(), path => HasExecuteBit(fileSystem, path))
    {
    }

    internal CommandLocator(IFileSystem fileSystem, Func<string, string?> getVariable, bool isWindows, Func<string, bool> isExecutable)
    {
        _fileSystem = fileSystem;
        _getVariable = getVariable;
        _isWindows = isWindows;
        _isExecutable = isExecutable;
    }

    // Null when no file of that name can be started. A relative path is one of the current folder.
    public string? Find(string program)
    {
        if (string.IsNullOrWhiteSpace(program))
        {
            return null;
        }

        var path = SearchPath.Find(_fileSystem, program, _getVariable("PATH"), ExtensionsFor(program), _isWindows, _isWindows ? _ => true : _isExecutable);
        return path is null ? null : _fileSystem.Path.GetFullPath(path);
    }

    private static bool HasExecuteBit(IFileSystem fileSystem, string path)
    {
        const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

        try
        {
            return OperatingSystem.IsWindows() || (fileSystem.File.GetUnixFileMode(path) & execute) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // On Windows app.exe as it is, and app or python3.12, whose dot starts no such extension, with those of PATHEXT.
    private IReadOnlyList<string> ExtensionsFor(string program)
    {
        if (!_isWindows || StartableExtensions.Contains(_fileSystem.Path.GetExtension(program), StringComparer.OrdinalIgnoreCase))
        {
            return [string.Empty];
        }

        return SearchPath.ReadExtensions(_getVariable("PATHEXT")).Where(extension => StartableExtensions.Contains(extension)).ToList();
    }
}
