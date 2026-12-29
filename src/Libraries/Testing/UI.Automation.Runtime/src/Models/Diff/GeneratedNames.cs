using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The generated names of the older recording by those of the newer one, one to one. Each pair of equal texts votes for
// its names, and the most votes win; of two pairs with the same number of votes the first one wins. known are the names
// that both tests gave one placeholder (KnownOf), which have a vote too, or stand before all votes when they are certain.
// A test may make a word part of such a name, as in <name>-changed; the name with another word is another one, whatever
// the votes: an older name that had its newer one by votes takes the one that it leaves. Only where that is a name of a
// placeholder, or one with a word too, both stay as they were voted.
internal sealed partial class GeneratedNames
{
    // at-<date>-<time>-<4>, the first part that all names of a run have.
    private const int PartsOfARun = 4;

    private readonly Dictionary<string, string> map = new(StringComparer.Ordinal);

    public GeneratedNames(IEnumerable<(IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> pairs, KnownNames given)
    {
        var known = given.Pairs;
        var votes = new List<(string From, string To)>();
        var counts = new Dictionary<(string From, string To), int>();
        foreach (var (older, newer) in pairs.Concat(known.Select(pair => ((IReadOnlyList<string>)[pair.Older], (IReadOnlyList<string>)[pair.Newer]))))
        {
            foreach (var vote in older.Zip(newer))
            {
                if (!counts.TryAdd(vote, 1))
                {
                    counts[vote]++;
                    continue;
                }

                votes.Add(vote);
            }
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (from, to) in (given.AreCertain ? known : []).Concat(votes.OrderByDescending(vote => counts[vote])))
        {
            if (!map.ContainsKey(from) && !taken.Contains(to))
            {
                map.Add(from, to);
                taken.Add(to);
            }
        }

        MapNamesWithAWord(known);
    }

    // The generated names that both tests gave one placeholder. They are certain when both tests gave the same placeholders
    // to generated names: a test that makes one name more numbers those after it anew, so <rst-1> is then not the same
    // thing in both.
    public static KnownNames KnownOf(InputModelFile older, ComparisonText olderText, InputModelFile newer, ComparisonText newerText)
    {
        static bool IsName(string value, ComparisonText text)
        {
            var names = new List<string>();
            return text.Normalize(value, names).Length > 0 && names is [var name] && string.Equals(name, value, StringComparison.Ordinal);
        }

        var target = ComparisonText.TargetNamesOf(older).Concat(ComparisonText.TargetNamesOf(newer)).ToHashSet(StringComparer.Ordinal);
        List<KeyValuePair<string, string>> NamesOf(InputModelFile input, ComparisonText text) => [.. input.Placeholders.Where(pair => !target.Contains(pair.Key) && IsName(pair.Value, text))];

        var left = NamesOf(older, olderText);
        var right = NamesOf(newer, newerText).ToDictionary(StringComparer.Ordinal);
        List<(string Older, string Newer)> pairs = [.. left.Where(pair => right.ContainsKey(pair.Key)).Select(pair => (pair.Value, right[pair.Key]))];
        return new KnownNames(pairs, AreCertain: pairs.Count == left.Count && pairs.Count == right.Count);
    }

    // Whether the older names are the newer ones by the map. A text may hold what only looks like a replaced name, so the
    // sides can have another number of them.
    public bool AreSame(IReadOnlyList<string> older, IReadOnlyList<string> newer)
    {
        return older.Count == newer.Count && older.Zip(newer).All(pair => string.Equals(map.GetValueOrDefault(pair.First), pair.Second, StringComparison.Ordinal));
    }

    // Whether pairs of one text whose names break the map are the same texts in another order, as a list that is sorted by
    // the names. Two names that change places inside one text are another text. A name that the map does not know is as good
    // as any other such name of the other side.
    public bool AreOnlyOrdered(IReadOnlyList<(IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> pairs)
    {
        static string TextOf(IEnumerable<string> names) => string.Concat(names.Select(name => $"{name}\n"));

        var known = map.Values.ToHashSet(StringComparer.Ordinal);
        var older = pairs.Select(pair => TextOf(pair.Older.Select(name => map.GetValueOrDefault(name, string.Empty)))).Order(StringComparer.Ordinal);
        var newer = pairs.Select(pair => TextOf(pair.Newer.Select(name => known.Contains(name) ? name : string.Empty))).Order(StringComparer.Ordinal);
        return older.SequenceEqual(newer, StringComparer.Ordinal);
    }

    // Whether the lines of one text are lists that are sorted by the generated names in them and cut after some lines, so
    // each may end with others: the names rise on both sides, and a line that the other side does not have stands behind its
    // last one there. One of its names is on no line there; else its names only changed places.
    public bool AreCutLists(IReadOnlyList<ComparedLine> older, IReadOnlyList<ComparedLine> newer)
    {
        static string JoinOf(IEnumerable<string> names) => string.Join('\n', names);
        static bool Rises(List<string> names) => names.Count > 1 && names.Zip(names.Skip(1)).All(pair => string.CompareOrdinal(pair.First, pair.Second) < 0);
        static bool Fits(IReadOnlyList<ComparedLine> lines, IReadOnlyList<ComparedLine> others, Dictionary<string, string> map)
        {
            List<string> theirs = [.. others.Select(line => JoinOf(line.Names))];
            var known = others.SelectMany(line => line.Names).ToHashSet(StringComparer.Ordinal);
            return lines.All(line => line.Names.All(map.ContainsKey)
                && JoinOf(line.Names.Select(name => map[name])) is var value
                && (theirs.Contains(value, StringComparer.Ordinal)
                    || (string.CompareOrdinal(value, theirs[^1]) > 0 && line.Names.Any(name => !known.Contains(map[name])))));
        }

        var back = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, to) in map)
        {
            back[to] = from;
        }

        return Rises([.. older.Select(line => JoinOf(line.Names))]) && Rises([.. newer.Select(line => JoinOf(line.Names))])
            && Fits(older, newer, map) && Fits(newer, older, back);
    }

    [GeneratedRegex(@"^(-[a-z]+)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    private void MapNamesWithAWord(IReadOnlyList<(string Older, string Newer)> known)
    {
        var given = known.Select(pair => pair.Older).ToHashSet(StringComparer.Ordinal);
        var roots = known
            .Where(pair => pair.Older.Split('-').Length > PartsOfARun && string.Equals(map.GetValueOrDefault(pair.Older), pair.Newer, StringComparison.Ordinal))
            .OrderByDescending(pair => pair.Older.Length)
            .ToList();
        var holders = map.ToDictionary(pair => pair.Value, string? (pair) => pair.Key, StringComparer.Ordinal);
        foreach (var name in map.Keys.Where(name => !given.Contains(name)).ToList())
        {
            var root = roots.Find(pair => name.StartsWith(pair.Older, StringComparison.Ordinal) && Words().IsMatch(name[pair.Older.Length..]));
            if (root.Older is null)
            {
                continue;
            }

            var (voted, own) = (map[name], root.Newer + name[root.Older.Length..]);
            var holder = holders.GetValueOrDefault(own);
            if (holder is null || !given.Contains(holder))
            {
                holders[voted] = holder;
                if (holder is not null)
                {
                    map[holder] = voted;
                }

                holders[own] = name;
                map[name] = own;
            }

            given.Add(name);
        }
    }
}
