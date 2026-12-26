using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// Finds the items that changed files affect: directly, and through the dependency graph.
/// </summary>
internal sealed class AffectedItemsCalculator(
    TriggersConfiguration configuration,
    RepositoryItems items,
    DependencyGraph graph,
    ChangeSet changes)
{
    /// <summary>
    /// Finds the items that are affected by some of the changed files.
    /// </summary>
    public AffectedItems Calculate(IEnumerable<string> changedFiles)
    {
        var search = new Search(items, graph);
        var ignoredFiles = new List<string>();

        foreach (var file in changedFiles.Order(StringComparer.Ordinal))
        {
            var users = graph.GetUsersOfFile(file).ToList();

            foreach (var user in users)
            {
                search.StartAtUser(user, CreateReason(ReasonKind.Input, file));
            }

            // After the users: a file that a build reads is an input, also when it is a Markdown file and those are ignored.
            if (configuration.Ignored.Any(pattern => pattern.IsMatch(file)))
            {
                if (users.Count < 1)
                {
                    ignoredFiles.Add(file);
                }

                continue;
            }

            if (configuration.Shared.Any(pattern => pattern.IsMatch(file)))
            {
                StartAtItems(items.All, ReasonKind.Shared, file);
                continue;
            }

            var owner = items.GetOwner(file);

            if (configuration.Inherited.Any(pattern => pattern.IsMatch(RepositoryPath.GetName(file))))
            {
                StartAtItems(items.GetAtOrBelow(RepositoryPath.GetFolder(file)).Append(owner), ReasonKind.Inherited, file);
                continue;
            }

            search.StartAtFile(owner.Path, file, CreateReason(ReasonKind.Changed, file));
        }

        return search.Finish() with { IgnoredFiles = ignoredFiles };

        void StartAtItems(IEnumerable<RepositoryItem> affectedItems, ReasonKind kind, string file)
        {
            var reason = CreateReason(kind, file);

            foreach (var item in affectedItems)
            {
                search.StartAtItem(item.Path, reason);
            }
        }
    }

    /// <summary>
    /// Gets every item, for a range whose changes are unknown.
    /// </summary>
    public AffectedItems CalculateEverything()
    {
        return AffectedItems.Create(items.All.Select(item => new AffectedItem(item.Path, [new TriggerReason(ReasonKind.Everything)])));
    }

    private TriggerReason CreateReason(ReasonKind kind, string file)
    {
        return new TriggerReason(kind) { File = file, Commit = changes.FindCommitOf(file)?.Id };
    }

    /// <summary>
    /// A breadth-first search through the users of the changed projects and items. It starts at everything that changed itself,
    /// so an item is reached on the shortest way, and an item that did not change itself was reached after the one it uses: the
    /// chain of reasons always ends at a change.
    /// </summary>
    private sealed class Search(RepositoryItems items, DependencyGraph graph)
    {
        private readonly SortedDictionary<string, List<TriggerReason>> _reasons = new(StringComparer.Ordinal);
        private readonly HashSet<string> _reachedProjects = new(StringComparer.Ordinal);
        private readonly Queue<(string Node, bool IsProject)> _queue = new();

        public void StartAtItem(string item, TriggerReason reason)
        {
            AddReason(item, reason);
            Reach(graph.GetProjects(item));
        }

        /// <summary>
        /// Starts at a changed file of an item: at the projects whose folder contains it. A file outside of all of them, such as
        /// a script next to <c>src</c> and <c>test</c>, can matter to each.
        /// </summary>
        public void StartAtFile(string item, string file, TriggerReason reason)
        {
            AddReason(item, reason);

            var projects = graph.GetProjects(item).ToList();
            var projectsWithFile = projects.Where(project => RepositoryPath.IsAtOrBelow(file, RepositoryPath.GetFolder(project))).ToList();
            Reach(projectsWithFile.Count > 0 ? projectsWithFile : projects);
        }

        public void StartAtUser(string user, TriggerReason reason)
        {
            if (!graph.IsProject(user))
            {
                StartAtItem(user, reason);
                return;
            }

            AddReason(graph.GetItemOfProject(user), reason);
            Reach([user]);
        }

        public AffectedItems Finish()
        {
            while (_queue.TryDequeue(out var next))
            {
                if (next.IsProject)
                {
                    VisitUsersOfProject(next.Node);
                    continue;
                }

                VisitUsersOfItem(next.Node);
            }

            return AffectedItems.Create(_reasons.Select(item => new AffectedItem(item.Key, item.Value)));
        }

        private void VisitUsersOfProject(string project)
        {
            var item = graph.GetItemOfProject(project);

            foreach (var user in graph.GetUsersOfProject(project).Where(user => !_reachedProjects.Contains(user)))
            {
                AddDependencyReason(graph.GetItemOfProject(user), item, user);
                Reach([user]);
            }
        }

        private void VisitUsersOfItem(string item)
        {
            // A dependency on a workstead is a dependency on everything below it.
            foreach (var used in items.GetSelfAndAncestors(item))
            {
                foreach (var user in graph.GetUsersOfItem(used.Path))
                {
                    var projects = graph.GetProjects(user).Where(project => !_reachedProjects.Contains(project)).ToList();

                    if (projects.Count < 1 && _reasons.ContainsKey(user))
                    {
                        continue;
                    }

                    AddDependencyReason(user, item, Constants.MONOREPO_CONFIG_JSON);
                    Reach(projects);
                }
            }
        }

        private void Reach(IEnumerable<string> projects)
        {
            foreach (var project in projects)
            {
                if (_reachedProjects.Add(project))
                {
                    _queue.Enqueue((project, IsProject: true));
                }
            }
        }

        private void AddDependencyReason(string item, string via, string from)
        {
            // One way is enough to explain an item, and a reference inside of an item explains nothing.
            if (item == via || (_reasons.TryGetValue(item, out var reasons) && reasons.Any(reason => reason.Kind is ReasonKind.Dependency)))
            {
                return;
            }

            AddReason(item, new TriggerReason(ReasonKind.Dependency) { Via = via, From = from });
        }

        private void AddReason(string item, TriggerReason reason)
        {
            if (!_reasons.TryGetValue(item, out var reasons))
            {
                _reasons.Add(item, reasons = []);
                _queue.Enqueue((item, IsProject: false));
            }

            // Two projects of an item can read the same file.
            if (!reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }
    }
}
