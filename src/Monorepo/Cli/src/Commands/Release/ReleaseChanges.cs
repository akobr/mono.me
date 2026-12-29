using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.ConventionalCommits;
using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.Versioning;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Commands.Release;

/// <summary>
/// The changes of a release, sorted by their effect on the version.
/// </summary>
public sealed class ReleaseChanges
{
    public static readonly ReleaseChanges Empty = new(new GitHistoryReport([], []), new ReleaseChangesOptions());

    public ReleaseChanges(GitHistoryReport report, ReleaseChangesOptions options)
    {
        var messages = report.Changes.Select(change => change.Message).ToList();

        Major = messages.Where(message => message.IsBreakingChange || options.Major.Contains(message.Type)).ToList();
        Minor = messages.Where(message => options.Minor.Contains(message.Type)).ToList();
        Patch = messages.Where(message => options.Patch.Contains(message.Type)).ToList();
        Harmless = messages.Where(message => options.Harmless.Contains(message.Type)).ToList();
        Unknown = report.UnknownChanges;
        IsEmpty = report.Changes.Count < 1 && report.UnknownChanges.Count < 1;
    }

    public IReadOnlyList<IConventionalMessage> Major { get; }

    public IReadOnlyList<IConventionalMessage> Minor { get; }

    public IReadOnlyList<IConventionalMessage> Patch { get; }

    public IReadOnlyList<IConventionalMessage> Harmless { get; }

    public IReadOnlyList<Commit> Unknown { get; }

    public bool IsEmpty { get; }

    public ReleaseChange Greatest => this switch
    {
        { Major.Count: > 0 } => ReleaseChange.Major,
        { Minor.Count: > 0 } => ReleaseChange.Minor,
        { Patch.Count: > 0 } => ReleaseChange.Patch,
        _ => ReleaseChange.None,
    };
}
