namespace _42.Testing.UI.Automation;

// The paths of a recording store: names separated by '/', relative to the store's root, e.g.
// SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm. No name is empty, '.' or '..', and none holds '\', ':', a character
// that a file name on Windows cannot hold (*?"<>|) or a control character, so every kind of store can keep every path,
// and none leaves the root. A prefix of a listing may also be empty, or end with '/'.
public static class RecordingStorePaths
{
    public const char Separator = '/';

    private static readonly char[] ForbiddenCharacters = ['\\', ':', '*', '?', '"', '<', '>', '|'];

    public static bool IsPath(string? path)
    {
        return !string.IsNullOrEmpty(path) && path.Split(Separator).All(IsName);
    }

    public static bool IsPrefix(string? prefix)
    {
        if (prefix is null)
        {
            return false;
        }

        // The last name of a prefix may be partial or empty: "SCH-TYP-06/case-" or "SCH-TYP-06/".
        var names = prefix.Split(Separator);
        return names.Take(names.Length - 1).All(IsName) && (names[^1].Length == 0 || IsName(names[^1]));
    }

    // The path; throws ArgumentException for one that is not a path of a store.
    public static string CheckPath(string path, string? parameterName = null)
    {
        ArgumentNullException.ThrowIfNull(path, parameterName);
        return IsPath(path) ? path : throw new ArgumentException(Problem(path), parameterName);
    }

    // The prefix; throws ArgumentException for one that is not a prefix of a store's paths.
    public static string CheckPrefix(string prefix, string? parameterName = null)
    {
        ArgumentNullException.ThrowIfNull(prefix, parameterName);
        return IsPrefix(prefix) ? prefix : throw new ArgumentException(Problem(prefix), parameterName);
    }

    // folder/name, or name alone for an empty folder; the folder may end with '/'.
    public static string Combine(string folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);

        var trimmed = folder.TrimEnd(Separator);
        return trimmed.Length == 0 ? name : $"{trimmed}{Separator}{name}";
    }

    // The last name of a path, its file name.
    public static string NameOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path[(path.LastIndexOf(Separator) + 1)..];
    }

    private static bool IsName(string name)
    {
        return name.Length > 0
            && name is not "." and not ".."
            && name.IndexOfAny(ForbiddenCharacters) < 0
            && !name.Any(char.IsControl);
    }

    private static string Problem(string path)
    {
        return $"'{path}' is not a path of a recording store: names separated by '/', none empty, '.' or '..', and none with '\\', ':', *?\"<>| or a control character.";
    }
}
