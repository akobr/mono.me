using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using _42.Monorepo.Cli.ConventionalCommits;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

public sealed class ChangeDetector : IChangeDetector
{
    private readonly ConventionalParser _parser = new(null);

    public ChangeSet Detect(IRepository repository, CommitRange range, CancellationToken cancellationToken = default)
    {
        var head = GetCommit(repository, range.Head);
        var lastCommit = GetCommit(repository, range.LastCommit);

        if (range.Base is null)
        {
            // Without a base there is no list of commits. The last one is certain, so a release or a trailer in it still counts.
            return new ChangeSet([], [ReadCommit(repository, lastCommit)]) { UnknownReason = range.UnknownReason ?? "the range is unknown" };
        }

        var baseCommit = GetCommit(repository, range.Base);
        var files = GetFiles(repository, baseCommit.Tree, head.Tree).Order(StringComparer.Ordinal).ToList();

        var commits = repository.Commits
            .QueryBy(new CommitFilter
            {
                IncludeReachableFrom = lastCommit,
                ExcludeReachableFrom = GetCommit(repository, range.KnownCommit ?? range.Base),
                SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
            })
            .Select(commit =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ReadCommit(repository, commit);
            })
            .ToList();

        return new ChangeSet(files, commits);
    }

    private static Commit GetCommit(IRepository repository, string id)
    {
        return repository.FindCommit(id)
            ?? throw new TriggerException($"The commit {id} is not in the repository.");
    }

    private static HashSet<string> GetFiles(IRepository repository, Tree? oldTree, Tree newTree)
    {
        // Without the detection of renames: a moved file is one deleted and one added file, so both places count, and the
        // result does not depend on 'diff.renames' in the configuration of the machine.
        using var changes = repository.Diff.Compare<TreeChanges>(
            oldTree,
            newTree,
            new CompareOptions { Similarity = SimilarityOptions.None });

        return changes.Select(change => change.Path.Replace('\\', '/')).ToHashSet(StringComparer.Ordinal);
    }

    private RangeCommit ReadCommit(IRepository repository, Commit commit)
    {
        var parents = commit.Parents.ToList();
        var files = GetFiles(repository, parents.FirstOrDefault()?.Tree, commit.Tree);

        // What a merge brought in belongs to the merged commits. Its own are only the files that differ from every parent,
        // such as resolved conflicts.
        foreach (var parent in parents.Skip(1))
        {
            files.IntersectWith(GetFiles(repository, parent.Tree, commit.Tree));
        }

        var subject = GetSubject(commit.Message);
        var type = _parser.TryParseCommitMessage(subject, commit.Message, out var message)
            ? message.Type
            : null;

        return new RangeCommit(commit.Sha, subject, commit.Message, type, files);
    }

    // The first paragraph as one line, as git shows it. LibGit2Sharp finds no end of it in a message with the line ends of Windows.
    private static string GetSubject(string message)
    {
        return string.Join(' ', message
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Select(line => line.Trim())
            .SkipWhile(line => line.Length < 1)
            .TakeWhile(line => line.Length > 0));
    }
}
