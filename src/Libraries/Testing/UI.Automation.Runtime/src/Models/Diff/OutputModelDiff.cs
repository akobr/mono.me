namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Compares the outputs of two recordings of one test, a base (older) and a head (newer); pure. It follows the rules of
// the recording player (docs/42for.net/public/tools/recording-player: recording-compare.js and output-compare.js), so
// the table of a pull request and the page say the same; src/Libraries/Testing/conformance has the rules and the vectors
// that both run (ComparisonConformanceTests).
//
// The steps pair by their likeness (StepPairs), so a step that is put into a case is one difference and the renumbered
// ones after it are none. Without the timelines of both, or when only one of the timelines has steps (a test that was not
// narrated yet), they pair by their numbers, and PairingNote says so. The player borrows the steps of the other recording
// then and compares no output; the report has only the output to show.
//
// The texts are compared normalised (ComparisonText), without what changes in every run, and shown as the files have them.
// A difference is told once, at its first step.
public static class OutputModelDiff
{
    public static OutputDiff Compare(ComparedRecording older, ComparedRecording newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);

        var (steps, outputs, note) = Rows(older, newer);
        var byStep = outputs.ToDictionary(row => row.Step.Step);
        var changes = new List<OutputChange>();
        foreach (var step in steps)
        {
            if (ChangeOf(step, older.Output, newer.Output) is { } change)
            {
                changes.Add(change);
            }

            if (step is { Older: not null, Newer: not null } && byStep.TryGetValue(step.Step, out var row))
            {
                changes.AddRange(ChangesOf(row, outputs));
            }
        }

        return new OutputDiff(changes)
        {
            Cuts = [.. outputs.SelectMany(row => row.Cut.Select(observation => new OutputCut(row.Step.Step, observation)))],
            PairingNote = note,
        };
    }

    // The steps of the two recordings, what the output of those in both shows differently, and why the steps were paired
    // by their numbers (null when they were not).
    internal static (IReadOnlyList<StepRow> Steps, IReadOnlyList<OutputRow> Outputs, string? Note) Rows(ComparedRecording older, ComparedRecording newer)
    {
        var named = older.Input is not null && newer.Input is not null;
        var olderText = new ComparisonText(older.Input, older.Timeline?.Run.RunId, older.Timeline?.Run.Target, named);
        var newerText = new ComparisonText(newer.Input, newer.Timeline?.Run.RunId, newer.Timeline?.Run.Target, named);

        var note = PairingNoteOf(older, newer);
        var steps = StepPairs.Of(older, newer, olderText, newerText, byNumber: note is not null);

        // Events are compared only between two timelines whose steps are known to be the same ones.
        var known = note is null ? steps.Where(row => row is { Older: not null, Newer: not null }).SelectMany(NamesOfEvents) : [];
        var outputs = OutputRows.Of(
            older,
            newer,
            steps,
            new LineReader(older.Input, olderText, newer.Input, newerText, named),
            new LineReader(newer.Input, newerText, older.Input, olderText, named),
            known,
            named ? GeneratedNames.KnownOf(older.Input!, olderText, newer.Input!, newerText) : KnownNames.None);
        return (steps, outputs, note);
    }

    private static string? PairingNoteOf(ComparedRecording older, ComparedRecording newer)
    {
        var reason = (older.Timeline, newer.Timeline) switch
        {
            (null, null) => "no timeline of either",
            (null, _) => "no timeline of the base",
            (_, null) => "no timeline of the head",
            ({ Steps.Count: 0 }, { Steps.Count: > 0 }) => "the timeline of the base has no steps",
            ({ Steps.Count: > 0 }, { Steps.Count: 0 }) => "the timeline of the head has no steps",
            ({ Steps.Count: 0 }, { Steps.Count: 0 }) when HasSteps(older.Output) || HasSteps(newer.Output) => "neither timeline has steps",
            _ => null,
        };

        return reason is null ? null : $"the steps are paired by their numbers: {reason}";
    }

    private static bool HasSteps(OutputModelFile output)
    {
        return output.Steps.Any(step => step.Index != 0);
    }

    // The generated names of the events that a step has in both recordings.
    private static IEnumerable<(IReadOnlyList<string> Older, IReadOnlyList<string> Newer)> NamesOfEvents(StepRow row)
    {
        var (older, newer) = (row.Older!.Events, row.Newer!.Events);
        return TextSimilarity.LongestCommon([.. older.Select(item => item.Key)], [.. newer.Select(item => item.Key)])
            .Select(pair => (older[pair.Older].Names, newer[pair.Newer].Names));
    }

    // The change that a step itself is; null for one that both recordings have at one place, and for the row of a
    // replaced step of the base, which its replacement tells.
    private static OutputChange? ChangeOf(StepRow row, OutputModelFile older, OutputModelFile newer)
    {
        var kind = row.Status switch
        {
            StepStatus.Added => OutputChangeKind.StepAdded,
            StepStatus.Removed => OutputChangeKind.StepRemoved,
            StepStatus.Moved => OutputChangeKind.StepMoved,
            StepStatus.Replaced when row.Newer is not null => OutputChangeKind.StepReplaced,
            StepStatus.NotReached => OutputChangeKind.StepNotReached,
            _ => (OutputChangeKind?)null,
        };

        if (kind is null)
        {
            return null;
        }

        var before = row.Status == StepStatus.Replaced ? row.Counterpart : row.Older;
        return new OutputChange(kind.Value, row.Step)
        {
            PreviousStep = row.Newer is null ? null : before?.Step,
            Removed = kind == OutputChangeKind.StepMoved ? [] : NamesOf(older, before),
            Added = kind == OutputChangeKind.StepMoved ? [] : NamesOf(newer, row.Newer),
            Counts = kind != OutputChangeKind.StepNotReached,
        };
    }

    // The names of what a step observed.
    private static IReadOnlyList<string> NamesOf(OutputModelFile output, ComparedStep? step)
    {
        return step is null ? [] : [.. output.Steps.Where(item => item.Index == step.Step.Index).SelectMany(item => item.Observations.Select(pair => pair.Key))];
    }

    private static IEnumerable<OutputChange> ChangesOf(OutputRow row, IReadOnlyList<OutputRow> rows)
    {
        var step = row.Step.Step;
        if (row.Page is { Again: null } page)
        {
            yield return new OutputChange(OutputChangeKind.AnotherPage, step)
            {
                Observation = OutputModel.UrlObservation,
                Removed = [page.Older.Line],
                Added = [page.Newer.Line],
                AlsoIn = [.. rows.Where(other => other.Page?.Again == step && other.Page.Older.Key == page.Older.Key && other.Page.Newer.Key == page.Newer.Key).Select(other => other.Step.Step)],
            };
        }

        foreach (var block in row.Blocks)
        {
            var (value, lines) = (block.Value, block.Lines);
            yield return new OutputChange(value.Kind, step)
            {
                Observation = value.Observation,
                PreviousObservation = value.Previous,
                Path = value.Path,
                Removed = TextsOf(lines.Removed),
                Added = TextsOf(lines.Added),
                LinesBefore = TextsOf(lines.Before),
                LinesAfter = TextsOf(lines.After),
                Why = lines.Why,
                Toast = lines.Toast,
                Counts = block.Counts,
                Cut = row.Cut.Contains(value.Observation),
                AlsoIn = block.AlsoIn,
                NearlyIn = block.NearlyIn,
            };
        }
    }

    private static IReadOnlyList<string> TextsOf(IEnumerable<ComparedLine> lines)
    {
        return [.. lines.Select(line => line.Line)];
    }
}
