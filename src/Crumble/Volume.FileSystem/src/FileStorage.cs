using System.Buffers;

namespace _42.Crumble;

/// <summary>What the volumes in folders and the polling of their events have to know about files.</summary>
internal static class FileStorage
{
    /// <summary>The name of the store in the <see cref="VolumeMap"/>, and in messages.</summary>
    public const string StoreName = "file system";

    /// <summary>What a name needs, for a message.</summary>
    public const string NameRule =
        "it must not be empty or end with a space or a dot, have a control character or one of \\ : * ? \" < > |, be a name that Windows reserves such as NUL, or the one of a temporary file of the volume";

    private const string PartialSuffix = ".partial";

    /// <summary>
    /// U+FFFD stands for a byte that is not UTF-8. .NET lists a file with such a name on Linux, but cannot open it.
    /// </summary>
    private static readonly SearchValues<char> RefusedCharacters = SearchValues.Create("/\\:*?\"<>|\uFFFD");

    private static readonly string[] ReservedNames = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    /// <summary>
    /// Whether the name means one file on every system. The list is fixed: with the one of the system, an application that
    /// works on Linux would stop working on Windows.
    /// </summary>
    public static bool IsName(string name)
    {
        return name.Length > 0 && name[^1] is not (' ' or '.') && HasOnlyAllowedCharacters(name) && !IsReserved(name) && !IsPartial(name);
    }

    /// <summary>Whether all parts of the path are names.</summary>
    public static bool IsPath(string path) => path.Split('/').All(IsName);

    /// <summary>Whether a path can start with this text. The last part is only the beginning of a name.</summary>
    public static bool IsPrefix(string prefix)
    {
        var parts = prefix.Split('/');
        return parts[..^1].All(IsName) && HasOnlyAllowedCharacters(parts[^1]);
    }

    /// <summary>Creates a name for a file that is still written. No listing has it, and no path may name it.</summary>
    public static string CreatePartialName() => $".{Guid.NewGuid():N}{PartialSuffix}";

    public static bool IsPartial(string name)
    {
        return name.StartsWith('.')
            && name.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(name.AsSpan(1, Math.Max(0, name.Length - 1 - PartialSuffix.Length)), "N", out _);
    }

    private static bool HasOnlyAllowedCharacters(string name)
    {
        // half of a surrogate pair would become U+FFFD in the name of the file
        for (var index = 0; index < name.Length; index++)
        {
            if (char.IsSurrogate(name[index]) && !(index + 1 < name.Length && char.IsSurrogatePair(name[index], name[++index])))
            {
                return false;
            }
        }

        return !name.AsSpan().ContainsAny(RefusedCharacters) && !name.Any(char.IsControl);
    }

    /// <summary>Windows takes these names for devices, in each folder and with any extension.</summary>
    private static bool IsReserved(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var start = (dot < 0 ? name : name[..dot]).TrimEnd(' ').ToUpperInvariant();

        return ReservedNames.Contains(start)
            || (start.Length == 4
                && (start.StartsWith("COM", StringComparison.Ordinal) || start.StartsWith("LPT", StringComparison.Ordinal))
                && start[3] is (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3');
    }
}
