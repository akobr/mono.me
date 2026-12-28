using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// The commits to replay.
/// </summary>
internal sealed record HistorySelection
{
    /// <summary>
    /// The number of commits when nobody names a range and the default branch has nothing new.
    /// </summary>
    public const int DEFAULT_COUNT = 50;

    private const string HEAD = "HEAD";
    private const string SEPARATOR = "..";

    /// <summary>
    /// Gets the commit before the range with its name; null when the range starts with the first commit of the repository.
    /// </summary>
    public (string Name, Commit Tip)? From { get; init; }

    public required (string Name, Commit Tip) To { get; init; }

    /// <summary>
    /// Gets the hashes of all commits of the range, also of the ones that came with a merge.
    /// </summary>
    public required IReadOnlySet<string> Commits { get; init; }

    /// <summary>
    /// Gets what each step compares, the newest first.
    /// </summary>
    public required IReadOnlyList<CommitRange> Steps { get; init; }

    public required IReadOnlyList<string> Notes { get; init; }

    /// <exception cref="TriggerException">The range is not valid.</exception>
    public static HistorySelection Create(IRepository repository, HistoryRequest request)
    {
        repository.EnsureFullHistory();

        var notes = new List<string>();
        var (from, to) = request.Range is null
            ? GetDefaultRange(repository, request.Kind, notes)
            : GetRange(repository, request.Range, notes);

        var commits = GetCommits(repository, from?.Tip, to.Tip);

        return new HistorySelection
        {
            From = from,
            To = to,
            Commits = commits,
            Steps = request.AsOne
                ? CreateOneStep(repository, request.Kind, from, to, commits.Count, notes)
                : GetFirstParents(to.Tip).TakeWhile(commit => commits.Contains(commit.Sha)).Select(CreateStep).ToList(),
            Notes = notes,
        };
    }

    private static ((string Name, Commit Tip)? From, (string Name, Commit Tip) To) GetRange(IRepository repository, string range, List<string> notes)
    {
        if (range.Contains("...", StringComparison.Ordinal))
        {
            throw new TriggerException($"'{range}' has three dots. A range has two: <from>..<to> are the commits that <to> has and <from> has not.");
        }

        // No name of a branch or a tag can have two dots.
        var separator = range.IndexOf(SEPARATOR, StringComparison.Ordinal);

        if (separator < 0)
        {
            var itself = Find(range).Tip.Parents.Any() ? $", or '{range}~1..{range}' for the commit itself" : string.Empty;
            throw new TriggerException($"'{range}' is no range. Write '{range}..HEAD' for the commits after it{itself}.");
        }

        return (Find(range[..separator]), Find(range[(separator + SEPARATOR.Length)..]));

        (string Name, Commit Tip) Find(string revision)
        {
            var name = revision.Trim();

            // The short name of HEAD, which the library does not know. '@{1}' is something else.
            if (name is "" or ['@'] or ['@', '~' or '^', ..])
            {
                name = $"{HEAD}{name.TrimStart('@')}";
            }

            if (repository.FindCommit(name) is not { } commit)
            {
                throw new TriggerException($"'{name}' is no commit of this repository.");
            }

            if (repository.FindBranchBehindTag(name) is { } branch)
            {
                notes.Add($"'{name}' is a tag and a branch, and the tag counts, as in git. The branch is '{branch}'.");
            }

            return (name, commit);
        }
    }

    private static ((string Name, Commit Tip)? From, (string Name, Commit Tip) To) GetDefaultRange(IRepository repository, TriggerKind kind, List<string> notes)
    {
        var to = repository.Head.Tip
            ?? throw new TriggerException("The repository has no commit yet.");

        var defaultBranch = repository.FindDefaultBranch()
            ?? throw new TriggerException($"The default branch is unknown: there is no origin/HEAD, main or master. Name the commits and the branch: <from>..<to> {(kind is TriggerKind.Push ? "--branch" : "--target")} <name>.");

        var name = repository.GetDisplayName(defaultBranch.Name);

        if (!repository.IsAncestor(to, defaultBranch.Tip))
        {
            notes.Add($"No range is given, so these are the commits that '{name}' does not have. Name others with <from>..<to>, such as HEAD~1..HEAD.");
            return ((name, defaultBranch.Tip), (HEAD, to));
        }

        if (repository.Info.IsHeadDetached || repository.Head.FriendlyName != defaultBranch.Name)
        {
            notes.Add($"No range is given, and '{name}' has all commits of HEAD. Name others with <from>..<to>, such as HEAD~1..HEAD.");
            return ((name, defaultBranch.Tip), (HEAD, to));
        }

        var oldest = GetFirstParents(to).Take(DEFAULT_COUNT).Last();
        var from = oldest.Parents.FirstOrDefault();
        notes.Add($"No range is given, and '{defaultBranch.Name}' has nothing new, so these are its last commits, at most {DEFAULT_COUNT}. Name others with <from>..<to>.");
        return (from is null ? null : (ReasonText.Shorten(from.Sha), from), (HEAD, to));
    }

    private static HashSet<string> GetCommits(IRepository repository, Commit? from, Commit to)
    {
        var filter = new CommitFilter { IncludeReachableFrom = to };

        if (from is not null)
        {
            filter.ExcludeReachableFrom = from;
        }

        return repository.Commits.QueryBy(filter).Select(commit => commit.Sha).ToHashSet(StringComparer.Ordinal);
    }

    // A merged branch is behind the second parent, so it is one step: its merge commit.
    private static IEnumerable<Commit> GetFirstParents(Commit commit)
    {
        for (var current = commit; current is not null; current = current.Parents.FirstOrDefault())
        {
            yield return current;
        }
    }

    private static CommitRange CreateStep(Commit commit)
    {
        return commit.Parents.FirstOrDefault() is { } parent
            ? new CommitRange(parent.Sha, commit.Sha)
            : new CommitRange(null, commit.Sha) { UnknownReason = "there is no commit before it" };
    }

    private static IReadOnlyList<CommitRange> CreateOneStep(
        IRepository repository,
        TriggerKind kind,
        (string Name, Commit Tip)? from,
        (string Name, Commit Tip) to,
        int count,
        List<string> notes)
    {
        if (count < 1)
        {
            return [];
        }

        if (from is { } target && repository.FindRange(target, to.Tip, notes) is { } range)
        {
            if (range.Base != target.Tip.Sha)
            {
                notes.Add(kind is TriggerKind.PullRequest
                    ? $"'{target.Name}' has commits that '{to.Name}' does not have. A real pull request is planned with them merged, so it can start something else."
                    : $"'{target.Name}' has commits that '{to.Name}' does not have. A real push would be a forced one, which can start everything.");
            }

            return [range];
        }

        if (count > 1)
        {
            notes.Add($"Without a commit to compare with, only the message of the last of the {count} commits counts.");
        }

        var reason = from is null
            ? "there is no commit before the first one"
            : $"'{from.Value.Name}' and '{to.Name}' have no commit in common";

        return [new CommitRange(null, to.Tip.Sha) { UnknownReason = reason }];
    }
}
