using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The changed lines of a value in blocks: runs of lines that have no equal one in the other recording. Equal lines whose
// generated names break the map of the names are changed too (OutputChangeReason.Name), unless the lines of one text are
// only in another order (Order), because the same names stand in them, or because they are sorted by them and cut. The
// lines of a toast are blocks of their own.
internal static partial class LineBlocks
{
    public static IReadOnlyList<LineBlock> Of(ComparedValue value, GeneratedNames names)
    {
        var (older, newer) = (value.Older, value.Newer);
        var whys = new Dictionary<int, OutputChangeReason>();
        foreach (var group in value.Pairs.Where(pair => !names.AreSame(older[pair.Older].Names, newer[pair.Newer].Names)).GroupBy(pair => older[pair.Older].Key, StringComparer.Ordinal))
        {
            List<ComparedLine> LinesOf(IReadOnlyList<ComparedLine> lines) => [.. lines.Where(line => string.Equals(line.Key, group.Key, StringComparison.Ordinal))];

            var isOrder = names.AreOnlyOrdered([.. group.Select(pair => (older[pair.Older].Names, newer[pair.Newer].Names))]) || names.AreCutLists(LinesOf(older), LinesOf(newer));
            foreach (var (o, _) in group)
            {
                whys.Add(o, isOrder ? OutputChangeReason.Order : OutputChangeReason.Name);
            }
        }

        var kept = value.Pairs.Where(pair => !whys.ContainsKey(pair.Older)).Select(pair => pair.Newer).ToHashSet();
        var collector = new Collector(older, newer, kept);
        var (nextOlder, nextNewer) = (0, 0);
        foreach (var (a, b) in value.Pairs.Append((older.Count, newer.Count)))
        {
            if (a > nextOlder || b > nextNewer)
            {
                collector.TakeGap(nextOlder, a, nextNewer, b);
            }

            if (whys.TryGetValue(a, out var why))
            {
                collector.TakePair(why, a, b);
            }
            else
            {
                collector.Flush();
            }

            (nextOlder, nextNewer) = (a + 1, b + 1);
        }

        return collector.Blocks;
    }

    [GeneratedRegex("^- '?", RegexOptions.CultureInvariant)]
    private static partial Regex ListItem();

    // Which lines of a snapshot are inside a region of toasts, the line of the region itself included.
    private static bool[] AreInToast(IReadOnlyList<ComparedLine> lines)
    {
        var inside = new bool[lines.Count];
        var region = -1;
        foreach (var (index, line) in lines.Index())
        {
            var indent = TextSimilarity.IndentOf(line.Key);
            if (region >= 0 && indent <= region)
            {
                region = -1;
            }

            var item = region < 0 ? ListItem().Replace(line.Key[indent..], string.Empty) : string.Empty;
            if (ComparisonRules.Shared.ToastRegions.Any(name => item.StartsWith($"region \"{name}", StringComparison.Ordinal)))
            {
                region = indent;
            }

            inside[index] = region >= 0;
        }

        return inside;
    }

    // The run of changed lines that is being read, and the blocks that ended. Lines that are only in another order never
    // stand in a run with others.
    private sealed class Collector(IReadOnlyList<ComparedLine> older, IReadOnlyList<ComparedLine> newer, IReadOnlySet<int> kept)
    {
        private static readonly int Context = ComparisonRules.Shared.Blocks.Context;

        private readonly bool[] olderToasts = AreInToast(older);
        private readonly bool[] newerToasts = AreInToast(newer);
        private readonly List<LineBlock> blocks = [];
        private Run? run;

        public IReadOnlyList<LineBlock> Blocks => blocks;

        // The lines from o to a and from n to b, which have no equal one.
        public void TakeGap(int o, int a, int n, int b)
        {
            var current = RunOf(isOrder: false);
            current.Removed.AddRange(Enumerable.Range(o, a - o));
            current.Added.AddRange(Enumerable.Range(n, b - n));
            current.At = b;
        }

        // A pair of equal lines with other generated names.
        public void TakePair(OutputChangeReason why, int a, int b)
        {
            var current = RunOf(why == OutputChangeReason.Order);
            current.Removed.Add(a);
            current.Added.Add(b);
            current.Names += why == OutputChangeReason.Name ? 1 : 0;
        }

        public void Flush()
        {
            if (run is null)
            {
                return;
            }

            OutputChangeReason? why = run.IsOrder
                ? OutputChangeReason.Order
                : run.Names == run.Removed.Count && run.Names == run.Added.Count ? OutputChangeReason.Name : null;
            foreach (var isToast in (bool[])[false, true])
            {
                var removed = run.Removed.Where(index => olderToasts[index] == isToast).ToList();
                var added = run.Added.Where(index => newerToasts[index] == isToast).ToList();
                if (removed.Count + added.Count > 0)
                {
                    var (at, end) = added.Count > 0 ? (added[0], added[^1] + 1) : (run.At, run.At);
                    blocks.Add(new LineBlock(why, isToast, at, [.. removed.Select(index => older[index])], [.. added.Select(index => newer[index])], Around(at - Context, at), Around(end, end + Context)));
                }
            }

            run = null;
        }

        // The lines of a range that did not change themselves: another change or a toast may stand next to this one.
        private IReadOnlyList<ComparedLine> Around(int from, int to)
        {
            var (start, end) = (Math.Max(0, from), Math.Min(newer.Count, to));
            return [.. Enumerable.Range(start, Math.Max(0, end - start)).Where(kept.Contains).Select(index => newer[index])];
        }

        private Run RunOf(bool isOrder)
        {
            if (run?.IsOrder != isOrder)
            {
                Flush();
            }

            return run ??= new Run(isOrder);
        }

        private sealed class Run(bool isOrder)
        {
            public bool IsOrder { get; } = isOrder;

            public List<int> Removed { get; } = [];

            public List<int> Added { get; } = [];

            public int Names { get; set; }

            public int At { get; set; }
        }
    }
}
