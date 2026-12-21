using System;
using System.IO.Abstractions;

namespace _42.Platform.Cli.Services;

internal static class CacheFile
{
    // Written next to the file and moved over it, so a run that reads it meanwhile never sees half of it.
    public static void Write(IFileSystem fileSystem, string path, string content)
    {
        var directory = fileSystem.Path.GetDirectoryName(path);

        if (!string.IsNullOrEmpty(directory))
        {
            fileSystem.Directory.CreateDirectory(directory);
        }

        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        fileSystem.File.WriteAllText(temporary, content);

        try
        {
            fileSystem.File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (fileSystem.File.Exists(temporary))
            {
                fileSystem.File.Delete(temporary);
            }
        }
    }
}
