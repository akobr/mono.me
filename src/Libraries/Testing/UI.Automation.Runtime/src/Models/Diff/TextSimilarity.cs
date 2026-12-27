using System.Buffers;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The likeness of texts and the pairing of lists, as the recording player computes them (comparison-text.js): the same
// order of every loop and the same choice between two pairings that are equally good, because the shared vectors pin the
// result and not only its score.
internal static class TextSimilarity
{
    // A comparison of more cells than this is not made; the middle of the two lists is then all changed.
    private const int MaxCells = 4_000_000;

    // What a pair at the threshold itself still counts for.
    private const double LeastGain = 1e-6;

    // The words of a text in lower case: a placeholder in angle brackets, a run of letters, digits and '_', or one other
    // symbol. It reads code points and not chars, so a letter or a symbol outside the BMP is one, as with JavaScript's
    // flag u. The lower case of the capital I with a dot is two characters there, and the dot is no letter. A capital sigma
    // at the end of a word is another small letter there than here, so a Greek title that one recording has in capitals and
    // the other in small letters is less alike here.
    public static IReadOnlyList<string> WordsOf(string text)
    {
        var lower = text.ToLowerInvariant().Replace("\u0130", "i\u0307", StringComparison.Ordinal);
        var words = new List<string>();
        for (var index = 0; index < lower.Length;)
        {
            var end = PlaceholderEnd(lower, index);
            if (end < 0)
            {
                end = WordEnd(lower, index);
            }

            if (end == index)
            {
                end += SymbolLength(lower, index);
                if (IsSpace(lower[index]))
                {
                    index = end;
                    continue;
                }
            }

            words.Add(lower[index..end]);
            index = end;
        }

        return words;
    }

    // The white space of JavaScript, which has U+FEFF and not U+0085.
    public static bool IsSpace(char character)
    {
        return character == '\ufeff' || (character != '\u0085' && char.IsWhiteSpace(character));
    }

    // The number of white space characters that a line starts with.
    public static int IndentOf(string line)
    {
        var indent = 0;
        while (indent < line.Length && IsSpace(line[indent]))
        {
            indent++;
        }

        return indent;
    }

    // The pairs of a longest common subsequence of two lists of texts, their indexes, their common start and end first.
    public static List<(int Older, int Newer)> LongestCommon(IReadOnlyList<string> older, IReadOnlyList<string> newer)
    {
        var start = 0;
        while (start < older.Count && start < newer.Count && Same(older[start], newer[start]))
        {
            start++;
        }

        var end = 0;
        while (end < older.Count - start && end < newer.Count - start && Same(older[older.Count - 1 - end], newer[newer.Count - 1 - end]))
        {
            end++;
        }

        var pairs = new List<(int Older, int Newer)>(start + end);
        for (var index = 0; index < start; index++)
        {
            pairs.Add((index, index));
        }

        AddMiddle(older, newer, start, older.Count - start - end, newer.Count - start - end, pairs);
        for (var index = end; index > 0; index--)
        {
            pairs.Add((older.Count - index, newer.Count - index));
        }

        return pairs;
    }

    // How alike two texts are, 0 to 1: twice their common subsequence of words over the words of both.
    public static double Similarity(string left, string right)
    {
        if (Same(left, right))
        {
            return 1;
        }

        var (a, b) = (WordsOf(left), WordsOf(right));
        return a.Count + b.Count == 0 ? 1 : 2.0 * LongestCommon(a, b).Count / (a.Count + b.Count);
    }

    // Whether two texts are at least as alike as the threshold, by their words of letters and numbers alone: the signs are
    // the same in every line of a role, so with them any two buttons of one word would be alike. Long texts whose words
    // cannot reach the threshold are not compared.
    public static bool IsAlike(string left, string right, double threshold)
    {
        if (Same(left, right))
        {
            return true;
        }

        List<string> a = [.. WordsOf(left).Where(HasLetterOrNumber)];
        List<string> b = [.. WordsOf(right).Where(HasLetterOrNumber)];
        if (a.Count + b.Count == 0)
        {
            return false;
        }

        return 2.0 * CommonCount(a, b) / (a.Count + b.Count) >= threshold
            && 2.0 * LongestCommon(a, b).Count / (a.Count + b.Count) >= threshold;
    }

    // What the one text has in place of the other's words: the runs of words, signs and white space that they do not
    // share, each once, joined with a space.
    public static (string Older, string Newer) ReplacedWords(string left, string right)
    {
        var (a, b) = (PartsOf(left), PartsOf(right));
        var (older, newer) = (new List<string>(), new List<string>());
        var (i, j) = (0, 0);
        foreach (var (x, y) in LongestCommon(a, b).Append((a.Count, b.Count)))
        {
            if (x > i || y > j)
            {
                older.Add(string.Concat(a[i..x]));
                newer.Add(string.Concat(b[j..y]));
            }

            (i, j) = (x + 1, y + 1);
        }

        static string Join(IEnumerable<string> runs) => string.Join(' ', runs.Where(run => run.Length > 0).Distinct(StringComparer.Ordinal));

        return (Join(older), Join(newer));
    }

    // How many texts two lists have in common, whatever their order, each as often as both have it.
    public static int CommonCount(IEnumerable<string> older, IEnumerable<string> newer)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in older)
        {
            counts[text] = counts.GetValueOrDefault(text) + 1;
        }

        var common = 0;
        foreach (var text in newer)
        {
            if (counts.GetValueOrDefault(text) is var count and > 0)
            {
                counts[text] = count - 1;
                common++;
            }
        }

        return common;
    }

    // The pairing in order with the greatest sum of scores above the threshold: score(row, column) is 0 to 1.
    public static List<(int Row, int Column)> AlignByScore(int rows, int columns, Func<int, int, double> score, double threshold)
    {
        var best = new double[rows + 1, columns + 1];
        var gains = new double[rows, columns];
        for (var i = rows - 1; i >= 0; i--)
        {
            for (var j = columns - 1; j >= 0; j--)
            {
                var value = score(i, j);
                var paired = -1.0;
                gains[i, j] = -1;
                if (value >= threshold)
                {
                    gains[i, j] = value - threshold + LeastGain;
                    paired = gains[i, j] + best[i + 1, j + 1];
                }

                best[i, j] = Math.Max(paired, Math.Max(best[i + 1, j], best[i, j + 1]));
            }
        }

        var pairs = new List<(int Row, int Column)>();
        for (var (i, j) = (0, 0); i < rows && j < columns;)
        {
            // The very sum that was stored, so the comparison is exact.
            if (gains[i, j] >= 0 && best[i, j] == gains[i, j] + best[i + 1, j + 1])
            {
                pairs.Add((i++, j++));
            }
            else if (best[i + 1, j] >= best[i, j + 1])
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return pairs;
    }

    private static bool Same(string left, string right)
    {
        return string.Equals(left, right, StringComparison.Ordinal);
    }

    // The pairs of the parts between the common start and end.
    private static void AddMiddle(IReadOnlyList<string> older, IReadOnlyList<string> newer, int start, int rows, int columns, List<(int Older, int Newer)> pairs)
    {
        if (rows == 0 || columns == 0 || (rows + 1L) * (columns + 1L) > MaxCells)
        {
            return;
        }

        var lengths = new int[rows + 1, columns + 1];
        for (var i = rows - 1; i >= 0; i--)
        {
            for (var j = columns - 1; j >= 0; j--)
            {
                lengths[i, j] = Same(older[start + i], newer[start + j])
                    ? lengths[i + 1, j + 1] + 1
                    : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            }
        }

        for (var (i, j) = (0, 0); i < rows && j < columns;)
        {
            if (Same(older[start + i], newer[start + j]))
            {
                pairs.Add((start + i++, start + j++));
            }
            else if (lengths[i + 1, j] >= lengths[i, j + 1])
            {
                i++;
            }
            else
            {
                j++;
            }
        }
    }

    private static bool HasLetterOrNumber(string word)
    {
        return word.EnumerateRunes().Any(rune => Rune.IsLetter(rune) || Rune.IsNumber(rune));
    }

    // A text in its runs of white space, its words (letters, digits and '_') and its other symbols, as it is written.
    private static List<string> PartsOf(string text)
    {
        var parts = new List<string>();
        for (var index = 0; index < text.Length;)
        {
            var end = index;
            while (end < text.Length && IsSpace(text[end]))
            {
                end++;
            }

            end = end > index ? end : WordEnd(text, index);
            end = end > index ? end : index + SymbolLength(text, index);
            parts.Add(text[index..end]);
            index = end;
        }

        return parts;
    }

    // The end of a placeholder that starts at the index, "<" and at least one character that is no "<", ">" or space,
    // then ">"; -1 without one.
    private static int PlaceholderEnd(string text, int index)
    {
        if (text[index] != '<')
        {
            return -1;
        }

        var end = index + 1;
        while (end < text.Length && text[end] is not ('<' or '>') && !IsSpace(text[end]))
        {
            end++;
        }

        return end < text.Length && text[end] == '>' && end > index + 1 ? end + 1 : -1;
    }

    // The end of the run of letters, digits and '_' that starts at the index; the index itself without one.
    private static int WordEnd(string text, int index)
    {
        while (index < text.Length
            && Rune.DecodeFromUtf16(text.AsSpan(index), out var rune, out var length) == OperationStatus.Done
            && (Rune.IsLetter(rune) || Rune.IsNumber(rune) || rune.Value == '_'))
        {
            index += length;
        }

        return index;
    }

    // One code point; half of a surrogate pair is one too.
    private static int SymbolLength(string text, int index)
    {
        return char.IsSurrogatePair(text, index) ? 2 : 1;
    }
}
