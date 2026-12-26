using _42.Monorepo.Cli.ConventionalCommits;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.Triggers.Snapshots;
using Shouldly;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

/// <summary>
/// Everything a plan needs, from texts: the files of the commit, <c>mrepo.json</c>, and the commits of the range.
/// </summary>
internal sealed class PlanScenario
{
    private readonly Dictionary<string, string> _files = [];
    private readonly List<RangeCommit> _commits = [];

    public PlanScenario(string configuration)
    {
        _files[Constants.MONOREPO_CONFIG_JSON] = configuration;
    }

    public TriggerContext Context { get; set; } = PullRequest("feat/a", "main");

    /// <summary>
    /// Gets or sets the files that differ at the end; null for the ones of all commits.
    /// </summary>
    public IReadOnlyList<string>? ChangedFiles { get; set; }

    public string? UnknownRange { get; set; }

    public static TriggerContext PullRequest(string source, string target)
    {
        return new TriggerContext(TriggerKind.PullRequest, new CommitRange("base", "head")) { Source = source, Target = target };
    }

    public static TriggerContext Push(string branch)
    {
        return new TriggerContext(TriggerKind.Push, new CommitRange("base", "head")) { Branch = branch };
    }

    public PlanScenario WithFiles(params string[] files)
    {
        foreach (var file in files)
        {
            _files[file] = string.Empty;
        }

        return this;
    }

    public PlanScenario WithFile(string path, string text)
    {
        _files[path] = text;
        return this;
    }

    /// <summary>
    /// Adds a commit after the ones before it.
    /// </summary>
    public PlanScenario WithCommit(string message, params string[] files)
    {
        var subject = message.Split('\n')[0];
        var type = new ConventionalParser(null).TryParseCommitMessage(subject, message, out var parsed) ? parsed.Type : null;
        _commits.Insert(0, new RangeCommit($"commit{_commits.Count + 1}", subject, message, type, files));
        return this;
    }

    public TriggerPlan CreatePlan()
    {
        var snapshot = new MemorySnapshot(_files);
        var configuration = TriggersConfigurationReader.Read(_files[Constants.MONOREPO_CONFIG_JSON]);
        var items = RepositoryItems.Create(snapshot, configuration);
        var graph = Graphs.Create(snapshot, configuration, items);
        graph.Errors.ShouldBeEmpty();

        var coverages = configuration.Events.Keys.ToDictionary(name => name, name => EventCoverage.Create(name, configuration, items));
        var files = ChangedFiles ?? _commits.SelectMany(commit => commit.Files).Distinct().Order(StringComparer.Ordinal).ToList();

        var changes = UnknownRange is null
            ? new ChangeSet(files, _commits)
            : new ChangeSet([], _commits.Take(1).ToList()) { UnknownReason = UnknownRange };

        return TriggerPlanner.CreatePlan(new TriggerPlannerInput(Context, changes, snapshot, configuration, items, graph, coverages));
    }
}
