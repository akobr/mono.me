using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.InteropServices;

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
        : this(fileSystem, getVariable, OperatingSystem.IsWindows(), IsExecutableForUser)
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

    // Asked of the system: an execute bit may be one for other users only.
    private static bool IsExecutableForUser(string path)
    {
        return NativeMethods.Access(path, NativeMethods.X_OK) == 0;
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

    private static class NativeMethods
    {
        // The same number on Linux and macOS.
        public const int X_OK = 1;

        [DllImport("libc", EntryPoint = "access")]
        public static extern int Access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
    }
}
