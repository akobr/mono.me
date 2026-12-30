using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.ConventionalCommits;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Operations;
using LibGit2Sharp;
using Microsoft.Extensions.Options;

namespace _42.Monorepo.Cli.Git
{
    public class GitHistoryService : IGitHistoryService
    {
        private const int MaxUnknownChangesInReport = 200;

        private readonly ReleaseOptions _options;
        private readonly IGitRepositoryService _repositoryService;

        public GitHistoryService(
            IGitRepositoryService repositoryService,
            IOptions<ReleaseOptions> configuration)
        {
            _options = configuration.Value;
            _repositoryService = repositoryService;
        }

        public GitHistoryReport GetHistory(string targetedRepoRelativePath, IEnumerable<ObjectId> commitIdsToStop)
        {
            using var repo = _repositoryService.BuildRepository();
            return PrepareReport(repo, targetedRepoRelativePath, commitIdsToStop.Select(id => repo.Lookup<Commit>(id)));
        }

        public GitHistoryReport GetHistory(Repository repo, string targetedRepoRelativePath, IEnumerable<Commit> commitsToStop)
        {
            return PrepareReport(repo, targetedRepoRelativePath, commitsToStop);
        }

        public Commit? FindFirstCommit(Repository repo, Func<Commit, bool> predicate, int maxVisits = 200)
        {
            var toProcess = new Stack<Commit>();
            toProcess.Push(repo.Head.Tip);
            var visitNumber = 0;

            while (toProcess.Count > 0)
            {
                visitNumber++;
                var commit = toProcess.Pop();

                if (predicate(commit))
                {
                    return commit;
                }

                if (visitNumber > maxVisits)
                {
                    return null;
                }

                // register parents for processing
                foreach (var parent in commit.Parents)
                {
                    toProcess.Push(parent);
                }
            }

            return null;
        }

        private GitHistoryReport PrepareReport(Repository repo, string targetedRepoRelativePath, IEnumerable<Commit> commitsToStop)
        {
            var stopCommits = CreateStopSet(repo, commitsToStop);
            var visitedCommits = new HashSet<ObjectId>();
            var parser = new ConventionalParser(_options.IssueUrlTemplate);
            var changes = new List<(Commit, IConventionalMessage)>();
            var unknownCommits = new List<Commit>();
            var knownChangeTypeSet = new HashSet<string>(
                _options.Changes.Major
                    .Concat(_options.Changes.Minor)
                    .Concat(_options.Changes.Patch)
                    .Concat(_options.Changes.Harmless));

            var toProcess = new Stack<Commit>();
            toProcess.Push(repo.Head.Tip);

            while (toProcess.Count > 0)
            {
                var commit = toProcess.Pop();

                // stop at any release or already visited commit
                if (stopCommits.Contains(commit.Id)
                    || visitedCommits.Contains(commit.Id))
                {
                    continue;
                }

                // flag as visited
                visitedCommits.Add(commit.Id);

                // register parents for processing
                foreach (var parent in commit.Parents)
                {
                    toProcess.Push(parent);
                }

                // detect if the commit is relevant (there are some changes)
                if (!commit.IsRelevantCommit(repo, targetedRepoRelativePath))
                {
                    continue;
                }

                if (!parser.TryParseCommitMessage(commit.MessageShort, commit.Message, out var conventionalMessage))
                {
                    // as unknown change, the report has a limited number of them, but the walk goes on to the known changes behind them
                    if (unknownCommits.Count < MaxUnknownChangesInReport)
                    {
                        unknownCommits.Add(commit);
                    }
                }
                else
                {
                    // stop at any previous release commit
                    // TODO: [P2] what about reverted release commits
                    if (conventionalMessage.Type is "release" or ":bookmark:")
                    {
                        continue;
                    }

                    // store changes (unknown or known)
                    if (knownChangeTypeSet.Contains(conventionalMessage.Type))
                    {
                        changes.Add((commit, conventionalMessage));
                    }
                    else
                    {
                        unknownCommits.Add(commit);
                    }
                }
            }

            return new GitHistoryReport(changes, unknownCommits);
        }

        /// <summary>
        /// Gets the commits with their whole history. A merged branch can start far behind them, so there is no limit.
        /// </summary>
        private static ISet<ObjectId> CreateStopSet(Repository repo, IEnumerable<Commit> commitsToStop)
        {
            var commits = commitsToStop.ToList();

            if (commits.Count < 1)
            {
                return new HashSet<ObjectId>();
            }

            return repo.Commits
                .QueryBy(new CommitFilter { IncludeReachableFrom = commits, SortBy = CommitSortStrategies.None })
                .Select(commit => commit.Id)
                .ToHashSet();
        }
    }
}
