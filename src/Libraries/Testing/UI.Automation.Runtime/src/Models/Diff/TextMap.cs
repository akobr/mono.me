using System.Buffers;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Texts and what replaces them, in one pass, the longest first; of two with the same key the first one counts.
internal sealed class TextMap
{
    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
    private readonly string[] keys;

    public TextMap(IEnumerable<KeyValuePair<string, string>> values)
    {
        foreach (var (key, value) in values.Where(pair => pair.Key.Length > 0))
        {
            this.values.TryAdd(key, value);
        }

        keys = [.. this.values.Keys.OrderByDescending(key => key.Length)];
    }

    // wholeWords: only where no letter, digit, '_' or '-' is before or after the key.
    public string Replace(string text, bool wholeWords = false)
    {
        if (keys.Length == 0 || !keys.Any(key => text.Contains(key, StringComparison.Ordinal)))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length;)
        {
            var key = keys.FirstOrDefault(key => string.CompareOrdinal(text, index, key, 0, key.Length) == 0
                && (!wholeWords || IsWhole(text, index, index + key.Length)));
            if (key is null)
            {
                result.Append(text[index++]);
                continue;
            }

            result.Append(values[key]);
            index += key.Length;
        }

        return result.ToString();
    }

    private static bool IsWhole(string text, int start, int end)
    {
        return !(Rune.DecodeLastFromUtf16(text.AsSpan(0, start), out var before, out _) == OperationStatus.Done && IsNameRune(before))
            && !(Rune.DecodeFromUtf16(text.AsSpan(end), out var after, out _) == OperationStatus.Done && IsNameRune(after));
    }

    private static bool IsNameRune(Rune rune)
    {
        return Rune.IsLetter(rune) || Rune.IsNumber(rune) || rune.Value is '_' or '-';
    }
}
