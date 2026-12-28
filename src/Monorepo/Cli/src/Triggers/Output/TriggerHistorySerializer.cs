using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// The history as a JSON file for tools. The same commits always give the same bytes, so there is no time of the replay in it, and no
/// path of the machine.
/// </summary>
internal static class TriggerHistorySerializer
{
    public const int CURRENT_SCHEMA = 1;

    // The plans in it have the format of 'trigger plan'.
    private static readonly JsonSerializerOptions Options = new(TriggerPlanSerializer.Options) { NewLine = "\n" };

    public static string Serialize(TriggerHistory history, string toolVersion)
    {
        var file = new HistoryFile(
            CURRENT_SCHEMA,
            toolVersion,
            TriggerHistory.NOTICE,
            history.Context,
            history.AsOne,
            new RangeEntry(history.From, history.To),
            history.Filter,
            history.Notes,
            history.Replayed,
            history.Unplanned,
            history.Steps.Select(CreateStep).ToList());

        return JsonSerializer.Serialize(file, Options);
    }

    private static StepEntry CreateStep(HistoryStep step)
    {
        return new StepEntry(step.Base, step.Head, step.Commits, step.ChangedFiles, step.Notes, step.Plan, step.Errors);
    }

    private sealed record HistoryFile(
        int Schema,
        string Tool,
        string Notice,
        PlanContext Context,
        bool AsOne,
        RangeEntry Range,
        HistoryFilter Filter,
        IReadOnlyList<string> Notes,
        int Replayed,
        int Unplanned,
        IReadOnlyList<StepEntry> Steps);

    private sealed record RangeEntry(string? From, string To);

    // What the plan already says, such as the events that start, is not said again.
    private sealed record StepEntry(
        string? Base,
        string Head,
        IReadOnlyList<HistoryCommit> Commits,
        IReadOnlyList<string> ChangedFiles,
        IReadOnlyList<string> Notes,
        TriggerPlan? Plan,
        IReadOnlyList<string> Errors);
}
