using System.Globalization;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Two lists of lines as the lines of a unified diff: "- " for a line only in the first, "+ " for one only in the second,
// "  " for a line of context, from their longest common subsequence (the removed lines of a replaced run before the
// added ones). Each run of changes keeps 3 lines of context around it; runs closer than that share a hunk. A hunk gets
// the header "@@ -<line>,<count> +<line>,<count> @@" unless it is the only one and starts at the first line of both
// lists. The common start and end are taken off first, and a middle too large for the table is replaced whole.
internal static class LineDiff
{
    public const int Context = 3;

    // The most cells of the table of the longest common subsequence: 2,000 × 2,000 lines.
    private const long MaxCells = 4_000_000;

    public static IReadOnlyList<string> Of(IReadOnlyList<string> before, IReadOnlyList<string> after, int context = Context)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var operations = Operations(before, after);
        var changed = new List<int>();
        for (var index = 0; index < operations.Count; index++)
        {
            if (operations[index].Kind != ' ')
            {
                changed.Add(index);
            }
        }

        if (changed.Count == 0)
        {
            return [];
        }

        // The hunks: from the first change of a run less its context to the last change plus its context.
        var hunks = new List<(int Start, int End)>();
        var start = Math.Max(0, changed[0] - context);
        var end = Math.Min(operations.Count - 1, changed[0] + context);
        foreach (var index in changed.Skip(1))
        {
            if (index - context <= end + 1)
            {
                end = Math.Min(operations.Count - 1, index + context);
                continue;
            }

            hunks.Add((start, end));
            start = index - context;
            end = Math.Min(operations.Count - 1, index + context);
        }

        hunks.Add((start, end));

        var headers = hunks.Count > 1 || operations[hunks[0].Start].BeforeLine > 1 || operations[hunks[0].Start].AfterLine > 1;
        var lines = new List<string>();
        foreach (var (from, to) in hunks)
        {
            if (headers)
            {
                lines.Add(Header(operations, from, to));
            }

            for (var index = from; index <= to; index++)
            {
                lines.Add($"{operations[index].Kind} {operations[index].Text}");
            }
        }

        return lines;
    }

    // "@@ -12,7 +12,8 @@": the first line of the hunk in each list (1-based) and its count of lines there.
    private static string Header(IReadOnlyList<Operation> operations, int from, int to)
    {
        var hunk = operations.Skip(from).Take(to - from + 1).ToList();
        var beforeCount = hunk.Count(operation => operation.Kind != '+');
        var afterCount = hunk.Count(operation => operation.Kind != '-');
        var beforeStart = beforeCount == 0 ? hunk[0].BeforeLine - 1 : hunk[0].BeforeLine;
        var afterStart = afterCount == 0 ? hunk[0].AfterLine - 1 : hunk[0].AfterLine;
        return string.Create(CultureInfo.InvariantCulture, $"@@ -{beforeStart},{beforeCount} +{afterStart},{afterCount} @@");
    }

    // Every line of both lists once: ' ' for a common line, '-' and '+'. BeforeLine and AfterLine: the 1-based line the
    // operation is at, or would be at, in each list.
    private static List<Operation> Operations(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var prefix = 0;
        while (prefix < before.Count && prefix < after.Count && string.Equals(before[prefix], after[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < before.Count - prefix && suffix < after.Count - prefix
            && string.Equals(before[before.Count - 1 - suffix], after[after.Count - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        var operations = new List<Operation>(before.Count + after.Count);
        var beforeLine = 1;
        var afterLine = 1;
        void Add(char kind, string text)
        {
            operations.Add(new Operation(kind, text, beforeLine, afterLine));
            beforeLine += kind == '+' ? 0 : 1;
            afterLine += kind == '-' ? 0 : 1;
        }

        for (var index = 0; index < prefix; index++)
        {
            Add(' ', before[index]);
        }

        var middleBefore = before.Count - prefix - suffix;
        var middleAfter = after.Count - prefix - suffix;
        if ((long)(middleBefore + 1) * (middleAfter + 1) > MaxCells)
        {
            for (var index = 0; index < middleBefore; index++)
            {
                Add('-', before[prefix + index]);
            }

            for (var index = 0; index < middleAfter; index++)
            {
                Add('+', after[prefix + index]);
            }
        }
        else
        {
            // lengths[i, j]: the longest common subsequence of the middles from line i of before and line j of after on.
            var lengths = new int[middleBefore + 1, middleAfter + 1];
            for (var i = middleBefore - 1; i >= 0; i--)
            {
                for (var j = middleAfter - 1; j >= 0; j--)
                {
                    lengths[i, j] = string.Equals(before[prefix + i], after[prefix + j], StringComparison.Ordinal)
                        ? lengths[i + 1, j + 1] + 1
                        : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
                }
            }

            var b = 0;
            var a = 0;
            while (b < middleBefore || a < middleAfter)
            {
                if (b < middleBefore && a < middleAfter && string.Equals(before[prefix + b], after[prefix + a], StringComparison.Ordinal))
                {
                    Add(' ', before[prefix + b]);
                    b++;
                    a++;
                }
                else if (a >= middleAfter || (b < middleBefore && lengths[b + 1, a] >= lengths[b, a + 1]))
                {
                    Add('-', before[prefix + b]);
                    b++;
                }
                else
                {
                    Add('+', after[prefix + a]);
                    a++;
                }
            }
        }

        for (var index = before.Count - suffix; index < before.Count; index++)
        {
            Add(' ', before[index]);
        }

        return operations;
    }

    private sealed record Operation(char Kind, string Text, int BeforeLine, int AfterLine);
}
