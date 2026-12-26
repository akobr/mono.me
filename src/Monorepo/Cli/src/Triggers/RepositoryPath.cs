using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// Paths inside of a repository as git writes them: relative to the root, with forward slashes and case-sensitive.
/// </summary>
internal static class RepositoryPath
{
    public const string ROOT = Constants.ROOT_REPO_IDENTIFIER;

    /// <summary>
    /// Gets the canonical form of a path from a configuration or a commit: <c>./src\Area/</c> is <c>src/Area</c>. A path that
    /// leaves the repository stays as it is, and so is the path of nothing.
    /// </summary>
    public static string Normalize(string path)
    {
        return Combine(string.Empty, path) switch
        {
            null => path,
            "" => ROOT,
            var normalized => normalized,
        };
    }

    /// <summary>
    /// Resolves a relative path against a folder.
    /// </summary>
    /// <returns>The path; null when it leaves the repository or is absolute.</returns>
    public static string? Combine(string folder, string relativePath)
    {
        relativePath = relativePath.Trim().Replace('\\', '/');

        if (relativePath.StartsWith('/') || relativePath.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        var segments = new List<string>(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));

        foreach (var segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (segment)
            {
                case ".":
                    continue;

                case ".." when segments.Count < 1:
                    return null;

                case "..":
                    segments.RemoveAt(segments.Count - 1);
                    continue;

                default:
                    segments.Add(segment);
                    continue;
            }
        }

        return string.Join('/', segments);
    }

    /// <summary>
    /// Gets the folder of a path; empty for a path in the root.
    /// </summary>
    public static string GetFolder(string path)
    {
        var index = path.LastIndexOf('/');
        return index < 0 ? string.Empty : path[..index];
    }

    public static string GetName(string path)
    {
        return path[(path.LastIndexOf('/') + 1)..];
    }

    /// <summary>
    /// Determines whether a path is a folder (or the root, as <c>.</c> or empty) or lies anywhere below it.
    /// </summary>
    public static bool IsAtOrBelow(string path, string folder)
    {
        return folder is ROOT or ""
            || (path.StartsWith(folder, StringComparison.Ordinal)
                && (path.Length == folder.Length || path[folder.Length] == '/'));
    }
}
