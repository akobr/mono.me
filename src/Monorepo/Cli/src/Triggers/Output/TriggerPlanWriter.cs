using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// Writes a plan for people: as plain text for a console or a log, and as Markdown for the summary of a workflow run.
/// </summary>
internal static class TriggerPlanWriter
{
    public const string NOTHING_STARTS = "No event starts.";

    // A summary of a job has at most 1 MB, and nobody reads a list of 500 files.
    private const int MAXIMUM_ROWS = 50;
    private const int MAXIMUM_REASONS = 5;

    /// <summary>
    /// Creates the lines of the plan. Every line is safe for the log of GitHub Actions.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="withReasons">Whether to list the affected items with their chains of reasons, and the changed files.</param>
    public static IEnumerable<string> CreateText(TriggerPlan plan, bool withReasons)
    {
        return CreateDetails(plan, withReasons)
            .Prepend(DescribeRange(plan))
            .Prepend(DescribeContext(plan))
            .Select(LogText.CreateLine);
    }

    /// <summary>
    /// Creates the lines of a plan without the ones that say what it is a plan of. They are not made safe for a log yet.
    /// </summary>
    public static IEnumerable<string> CreateDetails(TriggerPlan plan, bool withReasons)
    {
        if (plan.UnknownRange is not null)
        {
            yield return DescribeUnknownRange(plan.UnknownRange);
        }

        foreach (var (stage, events) in GetStages(plan))
        {
            yield return string.Empty;
            yield return $"Stage {stage}";

            foreach (var planned in events)
            {
                yield return $"  {planned.Event} {planned.Item}";
                yield return $"    script '{planned.Script}' on {planned.Runner}{DescribeEnvironment(planned)}";
                yield return $"    {planned.Reason}";
            }
        }

        if (!GetStages(plan).Any())
        {
            yield return string.Empty;
            yield return NOTHING_STARTS;
        }

        var skipped = plan.Skipped.Where(skipped => withReasons || skipped.IsAffected).ToList();

        if (skipped.Count > 0)
        {
            yield return string.Empty;
            yield return "Skipped";

            foreach (var entry in skipped)
            {
                yield return $"  {entry.Event} {entry.Item}: {entry.Reason}";
            }
        }

        if (withReasons)
        {
            foreach (var line in CreateReasons(plan))
            {
                yield return line;
            }
        }

        foreach (var line in CreateList("Notes", plan.Notes).Concat(CreateList("Problems", plan.Problems)))
        {
            yield return line;
        }
    }

    public static string CreateMarkdown(TriggerPlan plan)
    {
        var builder = new StringBuilder();
        var affected = plan.Items.ToDictionary(item => item.Path);

        AppendLine("## Triggers");
        AppendLine();
        AppendLine($"{MarkdownText.Escape(DescribeContext(plan))}. {MarkdownText.Escape(DescribeRange(plan))}");
        AppendLine();

        if (plan.UnknownRange is not null)
        {
            AppendLine($"Every item counts as affected, because {MarkdownText.Escape(plan.UnknownRange)}.");
            AppendLine();
        }

        AppendList("Problems", plan.Problems);

        if (GetStages(plan).Any())
        {
            AppendTable(
                ["Stage", "Event", "Item", "Script", "Environment", "Why"],
                GetStages(plan).SelectMany(stage => stage.Events.Select(planned => new[]
                {
                    stage.Name,
                    planned.Event,
                    planned.Item,
                    planned.Script,
                    planned.Environment,
                    planned.Reason,
                })));
        }
        else
        {
            AppendLine(NOTHING_STARTS);
            AppendLine();
        }

        AppendDetails(
            "Skipped events",
            plan.Skipped,
            ["Event", "Item", "Why"],
            skipped => [skipped.Event, skipped.Item, skipped.Reason]);

        AppendDetails(
            "Affected items",
            plan.Items,
            ["Item", "Why"],
            item => [item.Path, ReasonText.DescribeChain(item, affected, plan.FindSubject)]);

        AppendDetails(
            "Changed files",
            plan.ChangedFiles,
            ["File"],
            file => [file]);

        AppendList("Notes", plan.Notes);
        return builder.ToString();

        // Always with a line feed, so the plan is the same on every system.
        void AppendLine(string line = "")
        {
            builder.Append(line).Append('\n');
        }

        void AppendTable(string[] headers, IEnumerable<string[]> rows)
        {
            AppendRow(headers);
            AppendRow(headers.Select(_ => "---"));

            foreach (var row in rows)
            {
                AppendRow(row.Select(MarkdownText.Escape));
            }

            AppendLine();
        }

        void AppendRow(IEnumerable<string> cells)
        {
            AppendLine($"| {string.Join(" | ", cells)} |");
        }

        void AppendDetails<T>(string title, IReadOnlyList<T> entries, string[] headers, Func<T, string[]> createRow)
        {
            if (entries.Count < 1)
            {
                return;
            }

            AppendLine($"<details><summary>{title} ({entries.Count})</summary>");
            AppendLine();
            AppendTable(headers, entries.Take(MAXIMUM_ROWS).Select(createRow));

            if (entries.Count > MAXIMUM_ROWS)
            {
                AppendLine($"And {entries.Count - MAXIMUM_ROWS} more; the file of the plan has all.");
                AppendLine();
            }

            AppendLine("</details>");
            AppendLine();
        }

        void AppendList(string title, IReadOnlyList<string> entries)
        {
            if (entries.Count < 1)
            {
                return;
            }

            AppendLine($"### {title}");
            AppendLine();

            foreach (var entry in entries.Take(MAXIMUM_ROWS))
            {
                AppendLine($"- {MarkdownText.Escape(entry)}");
            }

            if (entries.Count > MAXIMUM_ROWS)
            {
                AppendLine($"- And {entries.Count - MAXIMUM_ROWS} more; the file of the plan has all.");
            }

            AppendLine();
        }
    }

    /// <summary>
    /// Gets the stages that have an event, in their order.
    /// </summary>
    public static IEnumerable<(string Name, IReadOnlyList<PlannedEvent> Events)> GetStages(TriggerPlan plan)
    {
        return plan.Stages
            .Where(stage => stage.Value.Count > 0)
            .OrderBy(stage => stage.Key, StringComparer.Ordinal)
            .Select(stage => (stage.Key, stage.Value));
    }

    public static string DescribeUnknownRange(string reason)
    {
        return $"Every item counts as affected, because {reason}.";
    }

    /// <summary>
    /// Describes the first reasons of an item, each one with all steps of its chain, and counts the others.
    /// </summary>
    public static (IEnumerable<IEnumerable<string>> Reasons, int More) DescribeReasons(
        TriggerPlan plan,
        AffectedItem item,
        IReadOnlyDictionary<string, AffectedItem> affected)
    {
        var reasons = item.Reasons
            .Take(MAXIMUM_REASONS)
            .Select(reason => ReasonText.Follow(reason, affected).Select(step => ReasonText.Describe(step, plan.FindSubject)));

        return (reasons, Math.Max(0, item.Reasons.Count - MAXIMUM_REASONS));
    }

    private static IEnumerable<string> CreateReasons(TriggerPlan plan)
    {
        var affected = plan.Items.ToDictionary(item => item.Path);

        yield return string.Empty;
        yield return $"Affected items ({plan.Items.Count})";

        foreach (var item in plan.Items)
        {
            yield return $"  {item.Path}";

            var (reasons, more) = DescribeReasons(plan, item, affected);

            foreach (var steps in reasons)
            {
                yield return $"    {string.Join("; ", steps)}";
            }

            if (more > 0)
            {
                yield return $"    and {more} more reasons";
            }
        }

        foreach (var line in CreateList($"Changed files ({plan.ChangedFiles.Count})", plan.ChangedFiles)
                     .Concat(CreateList($"Ignored files ({plan.IgnoredFiles.Count})", plan.IgnoredFiles)))
        {
            yield return line;
        }
    }

    private static IEnumerable<string> CreateList(string title, IReadOnlyList<string> entries)
    {
        return entries.Count < 1
            ? []
            : entries.Select(entry => $"  {entry}").Prepend(title).Prepend(string.Empty);
    }

    private static string DescribeContext(TriggerPlan plan)
    {
        var context = plan.Context;
        var prefix = context.Local ? "Local run, planned as " : string.Empty;

        var text = context.Kind is TriggerKind.PullRequest
            ? $"{prefix}a pull request from '{context.Source}' to '{context.Target}'"
            : $"{prefix}a push to '{context.Branch}'";

        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string DescribeRange(TriggerPlan plan)
    {
        var range = plan.Base is null
            ? $"Commit {ReasonText.Shorten(plan.Head)}"
            : $"Commits {ReasonText.Shorten(plan.Base)}..{ReasonText.Shorten(plan.Head)}";

        var counts = new List<string>
        {
            Count(plan.Commits.Count, "commit"),
            Count(plan.ChangedFiles.Count, "changed file"),
            Count(plan.Items.Count, "affected item"),
        };

        return $"{range}: {string.Join(", ", counts)}.";

        static string Count(int count, string name)
        {
            return count == 1 ? $"1 {name}" : $"{count} {name}s";
        }
    }

    private static string DescribeEnvironment(PlannedEvent planned)
    {
        return planned.Environment.Length > 0 ? $" in the environment '{planned.Environment}'" : string.Empty;
    }
}
