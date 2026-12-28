using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// Writes a history for people as plain text, with the same words for the reasons as a plan.
/// </summary>
internal static class TriggerHistoryWriter
{
    private const int MAXIMUM_NAMES = 3;
    private const int MAXIMUM_CHAINS = 10;

    /// <summary>
    /// Creates the lines of the history. Every line is safe for the log of GitHub Actions.
    /// </summary>
    /// <param name="history">The history.</param>
    /// <param name="withReasons">Whether to write the whole plan of each step, as <c>trigger plan --explain</c> does.</param>
    public static IEnumerable<string> CreateText(TriggerHistory history, bool withReasons)
    {
        return CreateLines().Select(LogText.CreateLine);

        IEnumerable<string> CreateLines()
        {
            var knownNotes = new HashSet<string>();

            yield return $"{DescribeReplay(history)} {TriggerHistory.NOTICE}";
            yield return DescribeRange(history);

            foreach (var note in history.Notes)
            {
                yield return $"Note: {note}";
            }

            foreach (var step in history.Steps)
            {
                yield return string.Empty;
                yield return DescribeStep(history, step);

                foreach (var line in CreateStep(step, history.Filter, withReasons, knownNotes))
                {
                    yield return line.Length > 0 ? $"  {line}" : line;
                }
            }
        }
    }

    /// <summary>
    /// Describes what the commits are replayed as.
    /// </summary>
    public static string DescribeReplay(TriggerHistory history)
    {
        var context = history.Context;

        var (one, many, branches) = context.Kind is TriggerKind.PullRequest
            ? ("pull request", "pull requests", $"{(context.Source is null ? string.Empty : $"from '{context.Source}' ")}to '{context.Target}'")
            : ("push", "pushes", $"to '{context.Branch}'");

        return history.AsOne
            ? $"Replayed as one {one} {branches}."
            : $"Replayed as {many} {branches}, commit by commit.";
    }

    /// <summary>
    /// Describes the range, and how many of its commits are shown.
    /// </summary>
    public static string DescribeRange(TriggerHistory history)
    {
        var range = history.From is null
            ? $"Commits up to {ReasonText.Shorten(history.To)}"
            : $"Commits {ReasonText.Shorten(history.From)}..{ReasonText.Shorten(history.To)}";

        if (history.Replayed < 1)
        {
            return $"{range}: no commit.";
        }

        var name = history.AsOne ? "step" : "commit";
        var filter = history.Filter;

        var (count, fits) = filter switch
        {
            { IsEmpty: true } => (history.Steps.Count(step => step.Started.Count > 0), "started something"),
            { Event: null } => (history.Steps.Count, $"affected '{filter.Item}'"),
            { Item: null } => (history.Steps.Count, $"started '{filter.Event}'"),
            _ => (history.Steps.Count, $"started '{filter.Event}' for '{filter.Item}'"),
        };

        var consequence = (filter.IsEmpty, history.Unplanned) switch
        {
            (true, _) => string.Empty,
            (_, 1) => ", so nobody knows whether it fits",
            _ => ", so nobody knows whether they fit",
        };

        var unplanned = history.Unplanned > 0
            ? $" {Count(history.Unplanned, name)} cannot be planned{consequence}."
            : string.Empty;

        return $"{range}: {Count(history.Replayed, name)}, {(count < 1 ? "none" : count)} {fits}.{unplanned}";
    }

    /// <summary>
    /// Describes a step in one line: its commit, or with <see cref="TriggerHistory.AsOne"/> the range.
    /// </summary>
    public static string DescribeStep(TriggerHistory history, HistoryStep step)
    {
        var date = step.HeadCommit.Committed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return $"{ReasonText.Shorten(step.Head)}  {date}  {CreateTitle(history, step)}";
    }

    public static string CreateTitle(TriggerHistory history, HistoryStep step)
    {
        return history.AsOne
            ? $"{Count(step.Commits.Count, "commit")}, the last one is: {step.HeadCommit.Subject}"
            : step.HeadCommit.Subject;
    }

    /// <summary>
    /// Describes how much a step changed.
    /// </summary>
    public static string DescribeChanges(HistoryStep step)
    {
        var parts = new List<string>();

        if (step.Commits.Count > 1)
        {
            parts.Add(Count(step.Commits.Count, "commit"));
        }

        parts.Add(Count(step.ChangedFiles.Count, "changed file"));

        if (step.Plan is { } plan)
        {
            parts.Add(plan.Items.Count < 1 ? "no affected item" : Count(plan.Items.Count, "affected item"));
        }

        return string.Join(", ", parts);
    }

    private static IEnumerable<string> CreateStep(HistoryStep step, HistoryFilter filter, bool withReasons, HashSet<string> knownNotes)
    {
        yield return step.Plan is null || filter.Item is not null || withReasons
            ? DescribeChanges(step)
            : $"{DescribeChanges(step)}{NameItems(step.Plan)}";

        foreach (var note in step.Notes)
        {
            yield return $"Note: {note}";
        }

        if (step.Plan is null)
        {
            yield return "It cannot be planned:";

            foreach (var error in step.Errors)
            {
                yield return $"  {error}";
            }

            yield break;
        }

        if (filter.Item is not null)
        {
            foreach (var line in CreateMatchingItems(step.Plan, filter))
            {
                yield return line;
            }
        }

        foreach (var line in withReasons ? TriggerPlanWriter.CreateDetails(step.Plan, true) : CreateSummary(step, step.Plan, knownNotes))
        {
            yield return line;
        }
    }

    private static IEnumerable<string> CreateSummary(HistoryStep step, TriggerPlan plan, HashSet<string> knownNotes)
    {
        if (plan.UnknownRange is not null)
        {
            yield return TriggerPlanWriter.DescribeUnknownRange(plan.UnknownRange);
        }

        foreach (var (planned, _) in step.Started)
        {
            yield return $"{planned.Event} {planned.Item}";
            yield return $"  {planned.Reason}";
        }

        if (step.Started.Count < 1)
        {
            yield return TriggerPlanWriter.NOTHING_STARTS;
        }

        foreach (var skipped in plan.Skipped.Where(skipped => skipped.IsAffected))
        {
            yield return $"not started: {skipped.Event} {skipped.Item}: {skipped.Reason}";
        }

        foreach (var problem in plan.Problems)
        {
            yield return $"Problem: {problem}";
        }

        // Such as a trailer that does not count, but also a project that nobody can read, which every commit would repeat.
        foreach (var note in plan.Notes.Where(knownNotes.Add))
        {
            yield return $"Note: {note}";
        }
    }

    // What somebody asked for is not always among the first items, nor in the reason of an event.
    private static IEnumerable<string> CreateMatchingItems(TriggerPlan plan, HistoryFilter filter)
    {
        var affected = plan.Items.ToDictionary(item => item.Path);
        var matching = plan.Items.Where(item => filter.Contains(item.Path)).ToList();

        foreach (var item in matching.Take(MAXIMUM_CHAINS))
        {
            yield return $"affected: {item.Path}: {ReasonText.DescribeChain(item, affected, plan.FindSubject)}";
        }

        if (matching.Count > MAXIMUM_CHAINS)
        {
            yield return $"affected: and {matching.Count - MAXIMUM_CHAINS} more in '{filter.Item}'";
        }
    }

    private static string NameItems(TriggerPlan plan)
    {
        if (plan.Items.Count < 1)
        {
            return string.Empty;
        }

        var names = string.Join(", ", plan.Items.Take(MAXIMUM_NAMES).Select(item => item.Path));

        return plan.Items.Count > MAXIMUM_NAMES
            ? $": {names} and {plan.Items.Count - MAXIMUM_NAMES} more"
            : $": {names}";
    }

    private static string Count(int count, string name)
    {
        return count == 1 ? $"1 {name}" : $"{count} {name}s";
    }
}
