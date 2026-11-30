using System.IO;

namespace _42.Monorepo.Cli.Extensions
{
    public static class PathExtensions
    {
        /// <summary>
        /// Gets the path relative to a folder, with forward slashes on every platform (as the items of <c>mrepo.json</c> are written).
        /// </summary>
        /// <param name="path">The path to make relative.</param>
        /// <param name="relativeTo">The folder the result is relative to.</param>
        /// <returns>The relative path; empty when either argument is empty.</returns>
        public static string GetRelativePath(this string path, string relativeTo)
        {
            if (string.IsNullOrWhiteSpace(path)
                || string.IsNullOrWhiteSpace(relativeTo))
            {
                return string.Empty;
            }

            return Path.GetRelativePath(relativeTo, path)
                .Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static bool IsDirectorySeparator(this char character)
        {
            return character == Path.DirectorySeparatorChar
                   || character == Path.AltDirectorySeparatorChar;
        }

        public static string NormalizePath(this string? path)
        {
            return path?.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar) ?? string.Empty;
        }
    }
}
