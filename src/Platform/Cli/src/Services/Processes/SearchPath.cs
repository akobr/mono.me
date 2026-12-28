using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;

namespace _42.Platform.Cli.Services.Processes;

// The file that a command name starts, looked for as a shell does: in the folders of PATH in order, on Windows with the
// extensions of PATHEXT.
internal static class SearchPath
{
    // PATHEXT, or the extensions Windows has without it.
    public static IReadOnlyList<string> ReadExtensions(string? pathExtensions)
    {
        return (string.IsNullOrWhiteSpace(pathExtensions) ? ".COM;.EXE;.BAT;.CMD" : pathExtensions)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(extension => extension.ToLowerInvariant())
            .ToList();
    }

    // The first file of a folder and an extension that exists and matches; null when there is none. A name with a folder
    // is looked for there only. On Unix a backslash, a space and a quote are characters of a name like any other.
    public static string? Find(
        IFileSystem fileSystem,
        string executable,
        string? searchPath,
        IReadOnlyList<string> extensions,
        bool isWindows,
        Func<string, bool> isMatch)
    {
        var hasFolder = executable.Contains('/', StringComparison.Ordinal) || (isWindows && executable.Contains('\\', StringComparison.Ordinal));
        IEnumerable<string> folders = hasFolder
            ? [string.Empty]
            : ReadFolders(searchPath ?? string.Empty, isWindows);

        foreach (var folder in folders)
        {
            foreach (var extension in extensions)
            {
                try
                {
                    var candidate = hasFolder ? executable + extension : fileSystem.Path.Combine(folder, executable + extension);

                    if (fileSystem.File.Exists(candidate) && isMatch(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                    // A folder of the PATH that is no valid path.
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> ReadFolders(string searchPath, bool isWindows)
    {
        return isWindows
            ? searchPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(folder => folder.Trim('"'))
            : searchPath.Split(':', StringSplitOptions.RemoveEmptyEntries);
    }
}
