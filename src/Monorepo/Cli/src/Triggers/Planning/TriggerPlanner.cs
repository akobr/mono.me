using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Ranges;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// Decides which events run. It works only on its input, without git, files or the clock.
/// </summary>
internal sealed class TriggerPlanner
{
    /// <summary>
    /// The most jobs that one matrix of GitHub Actions takes. A plan above it is refused, never cut.
    /// </summary>
    public const int MAXIMUM_EVENTS = 256;

    private readonly TriggerPlannerInput _input;
    private readonly AffectedItemsCalculator _calculator;
    private readonly AffectedItems _affected;
    private readonly HashSet<string> _changedFiles;
    private readonly Dictionary<string, AffectedItems> _affectedByCommitTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AffectedItems> _released = new(StringComparer.Ordinal);
    private readonly List<string> _problems = [];
    private readonly List<string> _notes = [];

    private TriggerPlanner(TriggerPlannerInput input)
    {
        _input = input;
        _calculator = new AffectedItemsCalculator(input.Configuration, input.Items, input.Graph, input.Changes);
        _changedFiles = new HashSet<string>(input.Changes.Files, StringComparer.Ordinal);
        _affected = input.Changes.UnknownReason is null
            ? _calculator.Calculate(input.Changes.Files)
            : _calculator.CalculateEverything();
    }

    /// <exception cref="TriggerException">The plan has more events than a CI system can run.</exception>
    public static TriggerPlan CreatePlan(TriggerPlannerInput input)
    {
        return new TriggerPlanner(input).CreatePlan();
    }

    private static bool Matches(TriggerCondition condition, TriggerContext context)
    {
        return condition.Kind == context.Kind
            && IsAllowed(condition.Source, context.Source)
            && IsAllowed(condition.Target, context.Target)
            && IsAllowed(condition.Branches, context.Branch);

        static bool IsAllowed(IReadOnlyList<GlobPattern>? filter, string? branch)
        {
            return filter is null || (branch is not null && filter.Any(pattern => pattern.IsMatch(branch)));
        }
    }

    private static string Describe(IEnumerable<TriggerCondition> conditions)
    {
        return string.Join(" or ", conditions.Select(condition => condition.Kind switch
        {
            TriggerKind.PullRequest => $"a pull request{DescribeFilter(" from", condition.Source)}{DescribeFilter(" to", condition.Target)}{DescribeTypes(condition)}",
            _ => $"a push{DescribeFilter(" to", condition.Branches)}{DescribeTypes(condition)}",
        }));

        static string DescribeFilter(string preposition, IReadOnlyList<GlobPattern>? filter)
        {
            return filter is null ? string.Empty : $"{preposition} {string.Join(", ", filter)}";
        }

        static string DescribeTypes(TriggerCondition condition)
        {
            return condition.CommitTypes is null ? string.Empty : $" with a commit of the type {string.Join(", ", condition.CommitTypes)}";
        }
    }

    private static string Describe(RangeCommit commit)
    {
        return ReasonText.DescribeCommit(commit.Id, commit.Subject);
    }

    private TriggerPlan CreatePlan()
    {
        var requests = FindRequests();
        var planned = new List<(int Stage, PlannedEvent Event)>();
        var skipped = new List<SkippedEvent>();

        foreach (var definition in _input.Configuration.Events.Values
                     .OrderBy(definition => definition.Stage)
                     .ThenBy(definition => definition.Name, StringComparer.Ordinal))
        {
            foreach (var declared in _input.Coverages[definition.Name].Declarations)
            {
                var conditions = declared.Declaration.Conditions ?? definition.Conditions;
                var matching = conditions.Where(condition => Matches(condition, _input.Context)).ToList();
                var requested = requests.Where(request => request.Declared == declared).Select(request => request.Item).ToList();
                var affected = matching.Select(GetAffected).Aggregate(AffectedItems.None, (result, next) => result.Union(next));
                var covered = AffectedItems.Create(declared.CoveredItems
                    .Select(affected.Items.GetValueOrDefault)
                    .OfType<AffectedItem>());

                // A request replaces the conditions on files and types, but never the ones on branches.
                if (matching.Count > 0)
                {
                    covered = requested.Aggregate(covered, (result, item) => result.Union(AffectedItems.Create([item])));
                }

                if (covered.Items.Count > 0)
                {
                    planned.Add((definition.Stage, CreateEvent(declared, covered, affected)));
                    continue;
                }

                var isAffected = declared.CoveredItems.Any(_affected.Items.ContainsKey);
                skipped.Add(new SkippedEvent(definition.Name, declared.Item.Path, GetSkipReason(), isAffected || requested.Count > 0));

                string GetSkipReason()
                {
                    if (matching.Count < 1)
                    {
                        return $"it starts on {Describe(conditions)}";
                    }

                    return isAffected
                        ? $"no commit of the type {string.Join(", ", matching.SelectMany(condition => condition.CommitTypes ?? []).Distinct())} affects it"
                        : "nothing in it is affected";
                }
            }
        }

        if (planned.Count > MAXIMUM_EVENTS)
        {
            throw new TriggerException($"The plan has {planned.Count} events, and a workflow can run {MAXIMUM_EVENTS} jobs. Declare the events on worksteads instead of on every project.");
        }

        return new TriggerPlan
        {
            Context = new PlanContext(_input.Context.Kind)
            {
                Source = _input.Context.Source,
                Target = _input.Context.Target,
                Branch = _input.Context.Branch,
                Local = _input.Context.IsLocal,
            },
            Base = _input.Context.Range.Base,
            Head = _input.Context.Range.Head,
            UnknownRange = _input.Changes.UnknownReason,
            Commits = _input.Changes.Commits.Select(commit => new PlanCommit(commit.Id, commit.Subject)).ToList(),
            ChangedFiles = _input.Changes.Files,
            IgnoredFiles = _affected.IgnoredFiles,
            Items = _affected.Items.Values.ToList(),
            Stages = Enumerable
                .Range(TriggersConfigurationReader.MINIMUM_STAGE, TriggersConfigurationReader.MAXIMUM_STAGE)
                .ToDictionary(
                    stage => $"{stage}",
                    stage => (IReadOnlyList<PlannedEvent>)planned.Where(entry => entry.Stage == stage).Select(entry => entry.Event).ToList()),
            Skipped = skipped,
            Problems = _problems,
            Notes =
            [
                .. _input.Context.Notes,
                .. TriggersConfigurationValidator.GetNotes(_input.Configuration),
                .. _input.Graph.Notes,
                .. _notes,
            ],
        };
    }

    private AffectedItems GetAffected(TriggerCondition condition)
    {
        return condition.CommitTypes is null
            ? _affected
            : GetAffectedByCommitTypes(condition.CommitTypes);
    }

    /// <param name="declared">The declared event.</param>
    /// <param name="covered">The affected items that the event covers.</param>
    /// <param name="affected">All affected items of its conditions, to follow the reasons.</param>
    private PlannedEvent CreateEvent(DeclaredEvent declared, AffectedItems covered, AffectedItems affected)
    {
        var declaration = declared.Declaration;

        return new PlannedEvent(declaration.Event, declared.Item.Path)
        {
            Script = declaration.Script,
            Runner = declaration.Runner,
            Environment = declaration.Environment ?? string.Empty,
            Requires = declaration.Requires,
            Secrets = declaration.Secrets,
            Affected = covered.Items.Keys.ToList(),
            Reason = CreateReason(covered.Items.Values.ToList(), affected),
        };
    }

    private string CreateReason(IReadOnlyList<AffectedItem> covered, AffectedItems affected)
    {
        var first = ReasonText.FindClearest(covered);
        var chain = ReasonText.DescribeChain(first, affected.Items, id => _input.Changes.Commits.FirstOrDefault(commit => commit.Id == id)?.Subject);

        return covered.Count > 1
            ? $"{first.Path}: {chain} (and {covered.Count - 1} more affected {(covered.Count > 2 ? "items" : "item")})"
            : $"{first.Path}: {chain}";
    }

    /// <summary>
    /// Finds what the commits of some types affect. Only their files count, and only when they still differ at the end of the
    /// range; so a change that was reverted starts nothing.
    /// </summary>
    private AffectedItems GetAffectedByCommitTypes(IReadOnlyList<string> types)
    {
        // Unique, because the reader refuses a type with white space.
        var key = string.Join(' ', types.Select(type => type.ToLowerInvariant()).Order(StringComparer.Ordinal));

        if (_affectedByCommitTypes.TryGetValue(key, out var affected))
        {
            return affected;
        }

        var commits = _input.Changes.Commits
            .Where(commit => commit.Type is not null && types.Contains(commit.Type, StringComparer.OrdinalIgnoreCase))
            .ToLookup(commit => commit.Type!.Equals(ReleaseCommit.TYPE, StringComparison.OrdinalIgnoreCase));

        var files = commits[false]
            .SelectMany(GetRemainingFiles)
            .Distinct(StringComparer.Ordinal);

        affected = commits[true].Aggregate(_calculator.Calculate(files), (result, commit) => result.Union(GetReleased(commit)));
        _affectedByCommitTypes.Add(key, affected);
        return affected;
    }

    private IEnumerable<string> GetRemainingFiles(RangeCommit commit)
    {
        return _input.Changes.UnknownReason is null
            ? commit.Files.Where(_changedFiles.Contains)
            : commit.Files;
    }

    private AffectedItems GetReleased(RangeCommit commit)
    {
        // Several events can start on a release, but its problem is only one.
        if (!_released.TryGetValue(commit.Id, out var released))
        {
            _released.Add(commit.Id, released = FindReleased(commit));
        }

        return released;
    }

    private AffectedItems FindReleased(RangeCommit commit)
    {
        if (commit.Files.Count > 0 && !GetRemainingFiles(commit).Any())
        {
            _notes.Add($"The release in {Describe(commit)} does not count: its changes were taken back.");
            return AffectedItems.None;
        }

        if (ReleaseCommit.FindItem(commit.Subject, _input.Items) is not { } released)
        {
            _problems.Add($"The release commit {Describe(commit)} names no item of the repository; expected is 'release: release of <item>/v.<version>'.");
            return AffectedItems.None;
        }

        // Without the users of the item: a new version of a library does not release what uses it.
        return AffectedItems.Create(_input.Items
            .GetAtOrBelow(released.Path)
            .Where(item => ReleaseCommit.IsReleasedWith(item.Path, released.Path, _input.Snapshot))
            .Select(item => new AffectedItem(item.Path, [new TriggerReason(ReasonKind.Release) { Commit = commit.Id }])));
    }

    private List<(DeclaredEvent Declared, AffectedItem Item)> FindRequests()
    {
        var requests = new List<(DeclaredEvent Declared, AffectedItem Item)>();

        foreach (var commit in _input.Changes.Commits)
        {
            var trailers = CommitTrailers.Parse(commit.Message);

            foreach (var line in trailers.MisplacedLines)
            {
                _notes.Add($"The line '{CommitTrailers.KEY}: {line}' of {Describe(commit)} does not count: a trailer is at the end of the message.");
            }

            foreach (var request in trailers.Requests)
            {
                AddRequest(commit, request);
            }
        }

        return requests;

        void AddRequest(RangeCommit commit, string request)
        {
            var parts = request.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (parts.Length != 2)
            {
                Report("expected is an event and the path of an item");
                return;
            }

            if (!_input.Coverages.TryGetValue(parts[0], out var coverage))
            {
                Report($"there is no event '{parts[0]}'");
                return;
            }

            var path = RepositoryPath.Normalize(parts[1]);

            if (_input.Items.Find(path) is null)
            {
                Report($"there is no item '{path}'");
                return;
            }

            List<DeclaredEvent> declarations = coverage.Find(path) is { } responsible
                ? [responsible]
                : coverage.Declarations.Where(declared => RepositoryPath.IsAtOrBelow(declared.Item.Path, path)).ToList();

            if (declarations.Count < 1)
            {
                Report($"'{path}' has no event '{parts[0]}', nor does anything above or below it");
                return;
            }

            // A deployment has to be asked for by its own name, so it never deploys more than somebody expects.
            var other = declarations.Where(declared => declared.Declaration.Environment is not null && declared.Item.Path != path).ToList();

            if (other.Count > 0)
            {
                Report($"the event uses an environment, so the trailer has to name the item that declares it: {string.Join(", ", other.Select(declared => $"'{declared.Item.Path}'"))}");
                return;
            }

            foreach (var declared in declarations)
            {
                // A request for a workstead with several declarations below it asks each of them for everything.
                var item = RepositoryPath.IsAtOrBelow(path, declared.Item.Path) ? path : declared.Item.Path;
                requests.Add((declared, new AffectedItem(item, [new TriggerReason(ReasonKind.Requested) { Commit = commit.Id }])));
            }

            void Report(string reason)
            {
                _problems.Add($"The trailer '{CommitTrailers.KEY}: {request}' of {Describe(commit)} cannot be followed: {reason}.");
            }
        }
    }
}
