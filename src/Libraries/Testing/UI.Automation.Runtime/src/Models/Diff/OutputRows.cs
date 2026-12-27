using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// What the product showed differently in the steps that two recordings have in common: compareOutputs of the recording
// player's output-compare.js, which the shared vectors keep equal to this one. Each difference is told at the first step
// that has it, and the later steps point to it.
internal static class OutputRows
{
    private const string Url = OutputModel.UrlObservation;

    private const string Page = OutputModel.PageObservation;

    // The address of a page that has none, because it could not be read, as the player takes it.
    private const string NoAddress = "undefined";

    // steps: the rows of StepPairs in their order; known: the generated names of the events that both recordings have,
    // which vote for the map of the names before the lines of the output do; given: those of the placeholders that both
    // tests have.
    public static IReadOnlyList<OutputRow> Of(
        ComparedRecording older,
        ComparedRecording newer,
        IReadOnlyList<StepRow> steps,
        LineReader olderReader,
        LineReader newerReader,
        IEnumerable<(IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> known,
        KnownNames given)
    {
        var left = ObservationsOf(older.Output);
        var right = ObservationsOf(newer.Output);
        var compared = steps
            .Where(step => step is { Older: not null, Newer: not null })
            .Select(step => Compare(
                step,
                left.GetValueOrDefault(step.Older!.Step.Index) ?? [],
                right.GetValueOrDefault(step.Newer!.Step.Index) ?? [],
                olderReader,
                newerReader))
            .ToList();

        var equal = compared
            .SelectMany(step => step.Pairs)
            .Where(pair => pair.Older.Count > 0);
        var names = new GeneratedNames(known.Concat(equal), given);

        var rows = new List<OutputRow>();
        var roots = new List<Root>();
        foreach (var step in compared)
        {
            var row = TellOnce(step, names, rows, roots);
            if (!row.IsEmpty)
            {
                rows.Add(row);
            }
        }

        return rows;
    }

    private static Dictionary<int, JsonObject> ObservationsOf(OutputModelFile output)
    {
        var steps = new Dictionary<int, JsonObject>();
        foreach (var step in output.Steps)
        {
            steps[step.Index] = step.Observations;
        }

        return steps;
    }

    // The values of a step that are to compare. With another page at its end, the page and its address are not among them.
    private static ComparedOutput Compare(StepRow step, JsonObject older, JsonObject newer, LineReader olderReader, LineReader newerReader)
    {
        IReadOnlyList<ComparedLine> Read(LineReader reader, IEnumerable<string> lines) => [.. lines.Select(reader.Read)];

        var page = PageOf(older, newer, olderReader, newerReader);
        var values = new List<ComparedValue>();
        var cut = new List<string>();
        var equal = new List<(IReadOnlyList<string> Older, IReadOnlyList<string> Newer)>();
        foreach (var pair in Observations.Pair(older, newer, olderReader, newerReader))
        {
            if (page is not null && pair is { Name: Url or Page, Older: not null, Newer: not null })
            {
                continue;
            }

            var previous = pair.Renamed ? pair.Older : null;
            void Add(OutputChangeKind kind, IEnumerable<string> removed, IEnumerable<string> added)
            {
                values.Add(new ComparedValue(pair.Name, previous, null, kind, Read(olderReader, removed), Read(newerReader, added), []));
            }

            if (pair.Older is null)
            {
                Add(OutputChangeKind.Added, [], Observations.Describe(newer[pair.Name]));
                continue;
            }

            if (pair.Newer is null)
            {
                Add(OutputChangeKind.Removed, Observations.Describe(older[pair.Name]), []);
                continue;
            }

            var (before, after) = (older[pair.Older], newer[pair.Newer]);
            if (!string.Equals(Observations.KindOf(before), Observations.KindOf(after), StringComparison.Ordinal))
            {
                Add(OutputChangeKind.AnotherKind, Observations.Describe(before), Observations.Describe(after));
                continue;
            }

            if (Observations.IsCut(before) || Observations.IsCut(after))
            {
                cut.Add(pair.Name);
            }

            // The names in the name of an observation, such as the address of a request, are to be the same things too.
            var (oldName, newName) = (olderReader.Read(pair.Older), newerReader.Read(pair.Newer));
            if (!pair.Renamed && oldName.Names.Count > 0)
            {
                equal.Add((oldName.Names, newName.Names));
                values.Add(new ComparedValue(pair.Name, pair.Older, null, OutputChangeKind.Renamed, [oldName], [newName], [(0, 0)]));
            }

            var compared = new List<ComparedValue>();
            var differs = false;
            foreach (var (path, removed, added) in Observations.ValuesOf(before, after))
            {
                var (olderLines, newerLines) = (Read(olderReader, removed), Read(newerReader, added));
                var pairs = TextSimilarity.LongestCommon([.. olderLines.Select(line => line.Key)], [.. newerLines.Select(line => line.Key)]);
                equal.AddRange(pairs.Select(lines => (olderLines[lines.Older].Names, newerLines[lines.Newer].Names)));
                differs |= pairs.Count < olderLines.Count || pairs.Count < newerLines.Count;
                compared.Add(new ComparedValue(pair.Name, previous, path, OutputChangeKind.Lines, olderLines, newerLines, pairs));
            }

            // A renamed command with the same output is one change, its name.
            if (pair.Renamed && !differs)
            {
                Add(OutputChangeKind.Renamed, [pair.Older], [pair.Newer]);
                values[^1] = values[^1] with { Unless = compared };
            }
            else
            {
                values.AddRange(compared);
            }
        }

        return new ComparedOutput(step, page, values, cut, equal);
    }

    // The change of the page at the end of a step; null when both ended on the same page or one has no address to compare.
    private static PageChange? PageOf(JsonObject older, JsonObject newer, LineReader olderReader, LineReader newerReader)
    {
        if (Observations.KindOf(older[Url]) != Url || Observations.KindOf(newer[Url]) != Url)
        {
            return null;
        }

        static string AddressOf(JsonNode? observation) => observation!.AsObject().TryGetPropertyValue(Url, out var address) ? JsonText.LineOf(address) : NoAddress;

        var (before, after) = (olderReader.Read(AddressOf(older[Url])), newerReader.Read(AddressOf(newer[Url])));
        return string.Equals(before.Key, after.Key, StringComparison.Ordinal) ? null : new PageChange(before, after);
    }

    // The differences of a step, each either its own or a pointer to the earlier step that has it already. roots are the
    // differences of all steps so far.
    private static OutputRow TellOnce(ComparedOutput step, GeneratedNames names, List<OutputRow> rows, List<Root> roots)
    {
        var page = step.Page;
        if (page is not null)
        {
            page = page with { Again = rows.Find(row => row.Page is { } other && other.Older.Key == page.Older.Key && other.Newer.Key == page.Newer.Key)?.Step.Step };
        }

        // A command that is only called otherwise is that change alone, unless its output has the wrong one of two names.
        var values = step.Values.SelectMany(value => value.Unless is { } unless && unless.Any(item => LineBlocks.Of(item, names).Any(lines => lines.Why == OutputChangeReason.Name)) ? unless : [value]);
        var name = step.Step.Step;
        var found = values.SelectMany(value => LineBlocks.Of(value, names).Select(lines => new Root(name, new OutputBlock(value, lines)))).ToList();
        var earlier = FindEarlier(found, roots);
        var blocks = new List<OutputBlock>();
        var again = new List<(OutputChangeStep From, bool Near)>();
        foreach (var item in found)
        {
            if (!earlier.TryGetValue(item, out var known))
            {
                roots.Add(item);
                blocks.Add(item.Block);
                continue;
            }

            var steps = known.Near ? known.Root.Block.NearlyIn : known.Root.Block.AlsoIn;
            if (!steps.Contains(name))
            {
                steps.Add(name);
            }

            again.Add((known.Root.Step, known.Near));
        }

        return new OutputRow(step.Step, page, blocks, again, step.Cut);
    }

    // The difference of an earlier step for each one of this step that has one: the same one first, then one that is nearly
    // the same. Each earlier difference stands for one of this step only.
    private static Dictionary<Root, (Root Root, bool Near)> FindEarlier(IReadOnlyList<Root> found, IReadOnlyList<Root> roots)
    {
        var free = roots.ToList();
        var earlier = new Dictionary<Root, (Root Root, bool Near)>();
        foreach (var near in (bool[])[false, true])
        {
            foreach (var item in found.Where(item => !earlier.ContainsKey(item)).ToList())
            {
                var index = free.FindIndex(root => root.IsOf(item) && root.IsLike(item, near));
                if (index >= 0)
                {
                    earlier.Add(item, (free[index], near));
                    free.RemoveAt(index);
                }
            }
        }

        return earlier;
    }

    // The values of a step, and the generated names of its equal lines (Pairs).
    private sealed record ComparedOutput(
        StepRow Step,
        PageChange? Page,
        IReadOnlyList<ComparedValue> Values,
        IReadOnlyList<string> Cut,
        IReadOnlyList<(IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> Pairs);

    // A difference with the first step that has it, and its texts without the indent that all of its lines share, so the
    // same change at another depth of a page is the same.
    private sealed class Root
    {
        private readonly string removed;
        private readonly string added;
        private (string Older, string Newer)? edit;

        public Root(OutputChangeStep step, OutputBlock block)
        {
            Step = step;
            Block = block;
            var lines = block.Lines;
            var indent = lines.Removed.Concat(lines.Added).Min(line => TextSimilarity.IndentOf(line.Key));
            removed = string.Join('\n', lines.Removed.Select(line => line.Key[indent..]));
            added = string.Join('\n', lines.Added.Select(line => line.Key[indent..]));
        }

        public OutputChangeStep Step { get; }

        public OutputBlock Block { get; }

        // The words that the change replaces, and those that come in their place.
        private (string Older, string Newer) Edit => edit ??= TextSimilarity.ReplacedWords(removed, added);

        // Whether both are a change of one kind at one place of the output.
        public bool IsOf(Root other)
        {
            var (own, theirs) = (Block, other.Block);
            return own.Value.Observation == theirs.Value.Observation
                && own.Value.Path == theirs.Value.Path
                && own.Value.Kind == theirs.Value.Kind
                && own.Lines.Toast == theirs.Lines.Toast
                && own.Lines.Why == theirs.Lines.Why;
        }

        // Whether both are the same change, or nearly the same: their lines are alike, and so are the words that they
        // replace. The lines alone are not enough, because in a long line another word is a small part.
        public bool IsLike(Root other, bool near)
        {
            if (!near)
            {
                return removed == other.removed && added == other.added;
            }

            var rules = ComparisonRules.Shared.Blocks;
            return TextSimilarity.IsAlike(removed, other.removed, rules.Threshold)
                && TextSimilarity.IsAlike(added, other.added, rules.Threshold)
                && TextSimilarity.IsAlike(Edit.Older, other.Edit.Older, rules.ChangeThreshold)
                && TextSimilarity.IsAlike(Edit.Newer, other.Edit.Newer, rules.ChangeThreshold);
        }
    }
}
