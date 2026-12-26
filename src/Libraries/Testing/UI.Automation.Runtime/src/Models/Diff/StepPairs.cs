using System.Globalization;
using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Which step of the older recording is which of the newer one (pairSteps and mergeSteps of the recording player's
// recording-compare.js). The pairs keep the order and are the most alike on the whole, not each by its number, because a
// step that is put into a case renumbers every step after it. Of the rest, those much alike are moved, and two of one
// number in one gap replace each other. A recording whose steps are known by its output model alone pairs by the numbers.
internal static class StepPairs
{
    private const string PreparationNumber = "preparation";

    private const string Passed = "Passed";

    // The steps of both recordings in the order of the newer one, the older one's own where they were. byNumber: the
    // likeness of the steps is not known, because one side has no timeline or no steps in it.
    public static IReadOnlyList<StepRow> Of(ComparedRecording older, ComparedRecording newer, ComparisonText olderText, ComparisonText newerText, bool byNumber)
    {
        var left = StepsOf(older, olderText, byNumber);
        var right = StepsOf(newer, newerText, byNumber);
        var pairing = byNumber ? PairByNumber(left, right) : PairByLikeness(left, right);
        var rows = Merge(left, right, pairing);

        // A preparation that only one side has says nothing when nothing happened in it.
        rows.RemoveAll(row => (row.Older ?? row.Newer)!.IsPreparation && (row.Older is null || row.Newer is null) && (row.Older ?? row.Newer)!.Events.Count == 0 && !HasPreparation(older) && !HasPreparation(newer));
        MarkNotReached(rows, older.Timeline?.Outcome, row => row.Older);
        MarkNotReached(rows, newer.Timeline?.Outcome, row => row.Newer);
        return rows;
    }

    // Whether the product showed something before the first step.
    private static bool HasPreparation(ComparedRecording recording)
    {
        return recording.Output.Steps.Any(step => step.Index == 0);
    }

    // The preparation, then the steps of the recording: those of its timeline, or without any those of its output model,
    // which have no expected results and events. A recording that has anything has a preparation, also an empty one: its
    // output compares with the preparation's of the other side.
    private static List<ComparedStep> StepsOf(ComparedRecording recording, ComparisonText text, bool byNumber)
    {
        var steps = new List<ComparedStep>();
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);

        // A step without a number of the case has its title in place of it. The output model has the names of the target
        // as placeholders in it, which the title of a timeline has not, so by the numbers both sides take that one.
        var titles = byNumber ? recording.Output.Steps.GroupBy(step => step.Index).ToDictionary(group => group.Key, group => group.First().Title) : [];

        void Add(int index, int? caseStep, string title, string? expected, IReadOnlyList<TimelineFile.Event> events)
        {
            var normalized = index == 0 ? OutputChangeStep.Preparation : text.Normalize(title);
            var number = index == 0
                ? PreparationNumber
                : caseStep is { } step ? string.Create(CultureInfo.InvariantCulture, $"step:{step}") : $"title:{(titles.TryGetValue(index, out var name) ? text.Normalize(name) : normalized)}";
            var occurrence = occurrences[number] = occurrences.GetValueOrDefault(number) + 1;
            steps.Add(new ComparedStep(
                new OutputChangeStep(index, caseStep, occurrence, normalized),
                occurrence == 1 ? number : string.Create(CultureInfo.InvariantCulture, $"{number}#{occurrence}"),
                text.Normalize(expected ?? string.Empty),
                EventsOf(events, text)));
        }

        if (recording.Timeline is { Steps.Count: > 0 } or { Events.Count: > 0 } || recording.Output.Steps.Count > 0)
        {
            Add(0, null, OutputChangeStep.Preparation, null, recording.Timeline?.Events ?? []);
        }

        if (recording.Timeline is { Steps.Count: > 0 } timeline)
        {
            foreach (var step in timeline.Steps)
            {
                Add(step.Index, step.CaseStep, step.Title, step.Expected, step.Events);
            }
        }
        else
        {
            foreach (var step in recording.Output.Steps.Where(step => step.Index != 0))
            {
                Add(step.Index, step.CaseStep, step.Title, null, []);
            }
        }

        return steps;
    }

    // The events of a step; the same event several times in a row, such as a poll, is one. Two that differ only in a
    // generated name are two.
    private static List<ComparedEvent> EventsOf(IReadOnlyList<TimelineFile.Event> events, ComparisonText text)
    {
        var compared = new List<ComparedEvent>();
        foreach (var item in events)
        {
            var names = new List<string>();
            var key = $"{item.Kind}|{text.Normalize(item.Text, names)}|{(item.Passed ? "true" : "false")}";
            if (compared.Count == 0
                || !string.Equals(compared[^1].Key, key, StringComparison.Ordinal)
                || !compared[^1].Names.SequenceEqual(names, StringComparer.Ordinal))
            {
                compared.Add(new ComparedEvent(key, names));
            }
        }

        return compared;
    }

    // How alike two steps are, 0 to 1; what neither of them has says nothing about it. The preparation is only ever the
    // preparation.
    private static double ScoreOf(ComparedStep older, ComparedStep newer)
    {
        if (older.IsPreparation || newer.IsPreparation)
        {
            return older.IsPreparation && newer.IsPreparation ? 1 : 0;
        }

        var weights = ComparisonRules.Shared.Steps.Weights;
        var parts = new List<(double Weight, double Score)> { (weights.Title, TextSimilarity.Similarity(older.Step.Title, newer.Step.Title)) };
        if (older.Expected.Length + newer.Expected.Length > 0)
        {
            parts.Add((weights.Expected, TextSimilarity.Similarity(older.Expected, newer.Expected)));
        }

        if (older.Events.Count + newer.Events.Count > 0)
        {
            parts.Add((weights.Events, CommonEvents(older, newer)));
        }

        // The same sums as the player's, so a likeness at the very threshold is the same there.
        var whole = parts.Count == 3 ? 1 : parts.Aggregate(0.0, (sum, part) => sum + part.Weight);
        return parts.Aggregate(0.0, (sum, part) => sum + (part.Weight * part.Score)) / whole;
    }

    // The share of the events that two steps have in common, 0 to 1, whatever their order.
    private static double CommonEvents(ComparedStep older, ComparedStep newer)
    {
        return 2.0 * TextSimilarity.CommonCount(older.Events.Select(item => item.Key), newer.Events.Select(item => item.Key)) / (older.Events.Count + newer.Events.Count);
    }

    private static Pairing PairByNumber(List<ComparedStep> older, List<ComparedStep> newer)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (index, step) in older.Index())
        {
            numbers[step.Number] = index;
        }

        var pairs = TextSimilarity.LongestCommon([.. older.Select(step => step.Number)], [.. newer.Select(step => step.Number)]);
        var kept = pairs.Select(pair => pair.Older).ToHashSet();
        var moved = new List<(int Older, int Newer)>();
        foreach (var (index, step) in newer.Index())
        {
            if (numbers.TryGetValue(step.Number, out var from) && !kept.Contains(from))
            {
                moved.Add((from, index));
            }
        }

        return new Pairing(pairs, moved, Replaced(older, newer, pairs, moved));
    }

    private static Pairing PairByLikeness(List<ComparedStep> older, List<ComparedStep> newer)
    {
        var rules = ComparisonRules.Shared.Steps;
        var scores = new double[older.Count, newer.Count];
        var pairs = TextSimilarity.AlignByScore(
            older.Count,
            newer.Count,
            (o, n) =>
            {
                scores[o, n] = ScoreOf(older[o], newer[n]);
                return Math.Min(1, scores[o, n] + (string.Equals(older[o].Number, newer[n].Number, StringComparison.Ordinal) ? rules.SameNumberBonus : 0));
            },
            rules.Threshold);

        var takenOlder = pairs.Select(pair => pair.Row).ToHashSet();
        var takenNewer = pairs.Select(pair => pair.Column).ToHashSet();
        var alike = new List<(int Older, int Newer, double Score)>();
        for (var o = 0; o < older.Count; o++)
        {
            for (var n = 0; n < newer.Count; n++)
            {
                if (!takenOlder.Contains(o) && !takenNewer.Contains(n) && scores[o, n] >= rules.MovedThreshold)
                {
                    alike.Add((o, n, scores[o, n]));
                }
            }
        }

        // The best first; a stable sort, so equal ones stay in the order of the older recording.
        var moved = new List<(int Older, int Newer)>();
        foreach (var (o, n, _) in alike.OrderByDescending(pair => pair.Score))
        {
            if (!takenOlder.Contains(o) && !takenNewer.Contains(n))
            {
                takenOlder.Add(o);
                takenNewer.Add(n);
                moved.Add((o, n));
            }
        }

        return new Pairing(pairs, moved, Replaced(older, newer, pairs, moved));
    }

    // The steps of one number of the case that are only in one recording each, in the same gap between two pairs.
    private static List<(int Older, int Newer)> Replaced(List<ComparedStep> older, List<ComparedStep> newer, List<(int Older, int Newer)> pairs, List<(int Older, int Newer)> moved)
    {
        var movedOlder = moved.Select(pair => pair.Older).ToHashSet();
        var movedNewer = moved.Select(pair => pair.Newer).ToHashSet();
        var replaced = new List<(int Older, int Newer)>();
        var (o, n) = (0, 0);
        foreach (var (a, b) in pairs.Append((older.Count, newer.Count)))
        {
            for (; n < b; n++)
            {
                if (newer[n].Step.CaseStep is null || movedNewer.Contains(n))
                {
                    continue;
                }

                for (var from = o; from < a; from++)
                {
                    if (!movedOlder.Contains(from) && string.Equals(older[from].Number, newer[n].Number, StringComparison.Ordinal))
                    {
                        replaced.Add((from, n));
                        o = from + 1;
                        break;
                    }
                }
            }

            (o, n) = (a + 1, b + 1);
        }

        return replaced;
    }

    // The rows in the order of the newer recording, the older one's own where they were. In one gap the removed steps
    // come before the added ones, and a replaced one before its replacement.
    private static List<StepRow> Merge(List<ComparedStep> older, List<ComparedStep> newer, Pairing pairing)
    {
        var (pairs, moved, replaced) = pairing;
        var movedTo = moved.ToDictionary(pair => pair.Newer, pair => pair.Older);
        var movedFrom = moved.Select(pair => pair.Older).ToHashSet();
        var replacedBy = replaced.ToDictionary(pair => pair.Newer, pair => pair.Older);
        var replacementOf = replaced.ToDictionary(pair => pair.Older, pair => pair.Newer);
        var rows = new List<StepRow>();
        var (o, n) = (0, 0);

        void Flush(int end)
        {
            for (; o < end; o++)
            {
                if (!movedFrom.Contains(o))
                {
                    rows.Add(replacementOf.TryGetValue(o, out var by)
                        ? new StepRow(older[o], null, StepStatus.Replaced, newer[by])
                        : new StepRow(older[o], null, StepStatus.Removed));
                }
            }
        }

        foreach (var (a, b) in pairs.Append((older.Count, newer.Count)))
        {
            for (; n < b; n++)
            {
                var (olderIndex, newerIndex) = (o, n);
                var next = replaced.Where(pair => pair.Newer >= newerIndex && pair.Newer < b && pair.Older >= olderIndex).Select(pair => (int?)pair.Older).FirstOrDefault() ?? a;
                Flush(replacedBy.ContainsKey(n) ? next + 1 : next);
                rows.Add(movedTo.TryGetValue(n, out var from)
                    ? new StepRow(older[from], newer[n], StepStatus.Moved)
                    : replacedBy.TryGetValue(n, out var before)
                        ? new StepRow(null, newer[n], StepStatus.Replaced, older[before])
                        : new StepRow(null, newer[n], StepStatus.Added));
            }

            Flush(a);
            if (a < older.Count && b < newer.Count)
            {
                rows.Add(new StepRow(older[a], newer[b], StepStatus.Paired));
            }

            (o, n) = (a + 1, b + 1);
        }

        return rows;
    }

    // What a failed recording did not reach is not removed or added: the other one's steps after the last that both have.
    // The step that was put in the place of one that was reached is no step that was not.
    private static void MarkNotReached(List<StepRow> rows, string? outcome, Func<StepRow, ComparedStep?> sideOf)
    {
        if (string.IsNullOrEmpty(outcome) || string.Equals(outcome, Passed, StringComparison.Ordinal))
        {
            return;
        }

        for (var index = rows.FindLastIndex(row => row is { Older: not null, Newer: not null }) + 1; index < rows.Count; index++)
        {
            if (sideOf(rows[index]) is null && rows[index].Status != StepStatus.Replaced)
            {
                rows[index] = rows[index] with { Status = StepStatus.NotReached };
            }
        }
    }

    // Pairs of steps by their positions in the two lists: at one place, at another place, and of one number with nothing
    // else in common.
    private sealed record Pairing(List<(int Older, int Newer)> Pairs, List<(int Older, int Newer)> Moved, List<(int Older, int Newer)> Replaced);
}
