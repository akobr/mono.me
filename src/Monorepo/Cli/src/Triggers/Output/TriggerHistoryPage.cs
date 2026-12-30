using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.Output;

/// <summary>
/// The history as a page for people: one file with its script and style, which loads nothing. The same commits always give the same
/// bytes.
/// </summary>
internal static class TriggerHistoryPage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new TextConverter() },

        // Escapes also '<' and '&', so no text can end the element that the data are in.
        Encoder = JavaScriptEncoder.Default,
    };

    public static string Create(TriggerHistory history, string toolVersion)
    {
        return Create(history, toolVersion, ReadFile);
    }

    /// <param name="history">The history.</param>
    /// <param name="toolVersion">The version of this tool.</param>
    /// <param name="readFile">Reads one of the files that the page is made of by its name.</param>
    internal static string Create(TriggerHistory history, string toolVersion, Func<string, string> readFile)
    {
        var style = ReadNormalized("timeline.css");
        var script = ReadNormalized("timeline.js");

        // The page allows its own script and style by their hashes and forbids everything else, above all every request.
        var policy = $"default-src 'none'; script-src '{CreateHash(script)}'; style-src '{CreateHash(style)}'; base-uri 'none'; form-action 'none'";

        // The data come last, because only they have texts of others.
        return ReadNormalized("timeline.html")
            .Replace("<!--policy-->", policy, StringComparison.Ordinal)
            .Replace("<!--style-->", style, StringComparison.Ordinal)
            .Replace("<!--script-->", script, StringComparison.Ordinal)
            .Replace("<!--data-->", CreateData(history, toolVersion), StringComparison.Ordinal);

        // Git may check the files out with CRLF, and a browser reads a page with LF before it calculates the hashes.
        string ReadNormalized(string name)
        {
            return readFile(name).ReplaceLineEndings("\n");
        }
    }

    private static string CreateData(TriggerHistory history, string toolVersion)
    {
        var texts = new Table<string>();
        var lists = new ListTable();

        var data = new PageData
        {
            Range = $"{(history.From is null ? string.Empty : ReasonText.Shorten(history.From))}..{ReasonText.Shorten(history.To)}",
            Notice = TriggerHistory.NOTICE,
            Unit = history.AsOne ? "step" : "commit",
            About = [TriggerHistoryWriter.DescribeReplay(history), TriggerHistoryWriter.DescribeRange(history), $"Written by mrepo {toolVersion}."],
            Notes = history.Notes,
            Steps = history.Steps.Select(step => CreateStep(history, step, texts, lists)).ToList(),
            Texts = texts.Entries,
            Lists = lists.Entries,
        };

        return JsonSerializer.Serialize(data, Options);
    }

    private static StepData CreateStep(TriggerHistory history, HistoryStep step, Table<string> texts, ListTable lists)
    {
        var commit = step.HeadCommit;

        var data = new StepData
        {
            Id = step.Head,
            Title = TriggerHistoryWriter.CreateTitle(history, step),
            Author = commit.Author,
            Committed = commit.Committed,
            Written = commit.Written == commit.Committed ? null : commit.Written,
            Types = step.Commits.Select(entry => entry.Type?.ToLowerInvariant()).OfType<string>().Distinct().ToList(),
            Summary = $"{TriggerHistoryWriter.DescribeChanges(step)}.",
            Errors = step.Errors,
            Files = step.ChangedFiles,

            // The page already shows the only commit of a step as the step.
            Commits = step.Commits.Count > 1
                ? step.Commits.Select(entry => new CommitData(entry.Id, entry.Subject, entry.Author)).ToList()
                : [],
        };

        if (step.Plan is not { } plan)
        {
            return data with { Notes = step.Notes };
        }

        var affected = plan.Items.ToDictionary(item => item.Path);
        var covered = step.Started.ToDictionary(started => started.Planned, started => started.CoveredItems);

        return data with
        {
            Unknown = plan.UnknownRange is null ? null : TriggerPlanWriter.DescribeUnknownRange(plan.UnknownRange),
            Stages = TriggerPlanWriter.GetStages(plan)
                .Select(stage => new StageData(stage.Name, stage.Events.Select(CreateEvent).ToList()))
                .ToList(),
            Skipped = plan.Skipped,
            Problems = plan.Problems,
            Notes = [.. step.Notes, .. plan.Notes],
            Items = plan.Items.Select(CreateItem).ToList(),
            Asked = step.Started
                .SelectMany(started => started.Planned.Affected)
                .Where(path => !affected.ContainsKey(path))
                .Distinct()
                .ToList(),
            Ignored = plan.IgnoredFiles,

            // The script puts every item into the ones before it that contain it. The repository contains them all, but its path is '.',
            // and '-tools' is smaller.
            Map = lists.Add([.. step.AllItems.OrderBy(path => path is not RepositoryPath.ROOT)]),
        };

        EventData CreateEvent(PlannedEvent planned)
        {
            return new EventData(
                planned.Event,
                planned.Item,
                planned.Script,
                planned.Runner,
                planned.Environment,
                planned.Reason,
                planned.Affected,
                lists.Add(covered[planned]));
        }

        ItemData CreateItem(AffectedItem item)
        {
            var (reasons, more) = TriggerPlanWriter.DescribeReasons(plan, item, affected);
            return new ItemData(item.Path, GetMark(item), reasons.Select(steps => steps.Select(texts.Add).ToList()).ToList(), more);
        }
    }

    // What says the most wins: an item that changed itself often uses something else that changed too.
    private static string GetMark(AffectedItem item)
    {
        var kinds = item.Reasons.Select(reason => reason.Kind).ToHashSet();

        return kinds switch
        {
            _ when kinds.Contains(ReasonKind.Changed) => "changed",
            _ when kinds.Overlaps([ReasonKind.Input, ReasonKind.Shared, ReasonKind.Inherited]) => "input",
            _ when kinds.Contains(ReasonKind.Dependency) => "uses",
            _ when kinds.Contains(ReasonKind.Everything) => "everything",
            _ => "asked",
        };
    }

    private static string CreateHash(string text)
    {
        return $"sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}";
    }

    private static string ReadFile(string name)
    {
        using var stream = typeof(TriggerHistoryPage).Assembly.GetManifestResourceStream($"Timeline/{name}")
            ?? throw new InvalidOperationException($"The tool has no file '{name}' of the page.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // Everything the script of the page shows, so it has no second version of the wording. What repeats is in a table of its own, and
    // the steps have only the index: most commits have the same items as their neighbours, and the same uses of one item by another.
    private sealed record PageData
    {
        public required string Range { get; init; }

        public required string Notice { get; init; }

        // What the page counts.
        public required string Unit { get; init; }

        public required IReadOnlyList<string> About { get; init; }

        public required IReadOnlyList<string> Notes { get; init; }

        public required IReadOnlyList<StepData> Steps { get; init; }

        public required IReadOnlyList<string> Texts { get; init; }

        public required IReadOnlyList<IReadOnlyList<string>> Lists { get; init; }
    }

    private sealed record StepData
    {
        public required string Id { get; init; }

        public required string Title { get; init; }

        public required string Author { get; init; }

        public required DateTimeOffset Committed { get; init; }

        public DateTimeOffset? Written { get; init; }

        public required IReadOnlyList<string> Types { get; init; }

        public required string Summary { get; init; }

        public required IReadOnlyList<string> Errors { get; init; }

        public required IReadOnlyList<CommitData> Commits { get; init; }

        public required IReadOnlyList<string> Files { get; init; }

        public IReadOnlyList<string> Ignored { get; init; } = [];

        public string? Unknown { get; init; }

        public IReadOnlyList<StageData> Stages { get; init; } = [];

        public IReadOnlyList<SkippedEvent> Skipped { get; init; } = [];

        public IReadOnlyList<string> Problems { get; init; } = [];

        public IReadOnlyList<string> Notes { get; init; } = [];

        public IReadOnlyList<ItemData> Items { get; init; } = [];

        // Items that only a trailer or a release names.
        public IReadOnlyList<string> Asked { get; init; } = [];

        // The list with all items; null without a plan.
        public int? Map { get; init; }
    }

    private sealed record CommitData(string Id, string Subject, string Author);

    private sealed record StageData(string Name, IReadOnlyList<EventData> Events);

    private sealed record EventData(
        string Event,
        string Item,
        string Script,
        string Runner,
        string Environment,
        string Reason,
        IReadOnlyList<string> Affected,
        int Covered);

    private sealed record ItemData(string Path, string Mark, IReadOnlyList<IReadOnlyList<int>> Reasons, int More);

    private class Table<T>(IEqualityComparer<T>? comparer = null)
        where T : notnull
    {
        private readonly Dictionary<T, int> _indexes = new(comparer);
        private readonly List<T> _entries = [];

        public IReadOnlyList<T> Entries => _entries;

        public int Add(T entry)
        {
            if (!_indexes.TryGetValue(entry, out var index))
            {
                index = _entries.Count;
                _indexes.Add(entry, index);
                _entries.Add(entry);
            }

            return index;
        }
    }

    private sealed class ListTable() : Table<IReadOnlyList<string>>(new ListComparer());

    private sealed class ListComparer : IEqualityComparer<IReadOnlyList<string>>
    {
        public bool Equals(IReadOnlyList<string>? x, IReadOnlyList<string>? y)
        {
            return ReferenceEquals(x, y) || (x is not null && y is not null && x.SequenceEqual(y, StringComparer.Ordinal));
        }

        public int GetHashCode(IReadOnlyList<string> obj)
        {
            var hash = default(HashCode);

            foreach (var entry in obj)
            {
                hash.Add(entry, StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }

    /// <summary>
    /// Every text shows what would change it without being seen, such as a character that turns the direction of the rest of a line.
    /// The script finds items and files by their paths, so two of them must not become the same text.
    /// </summary>
    private sealed class TextConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            throw new NotSupportedException();
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(LogText.EscapeControls(value));
        }
    }
}
