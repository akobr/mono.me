using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// A change in the staging area, which the next commit would take.
/// </summary>
/// <param name="Kind">The kind of the change, as a user reads it.</param>
/// <param name="Path">The path in the repository, for a renamed file with the old one.</param>
public sealed record StagedChange(string Kind, string Path)
{
    /// <summary>
    /// Reads all staged changes, also the ones of an unknown kind. <see cref="RepositoryStatus.Staged"/> has only changed files.
    /// </summary>
    public static IReadOnlyList<StagedChange> ReadAll(IRepository repository)
    {
        var options = new StatusOptions { Show = StatusShowOption.IndexOnly, IncludeUntracked = false };

        return repository.RetrieveStatus(options)
            .Select(Create)
            .ToList();
    }

    private static StagedChange Create(StatusEntry entry)
    {
        // A renamed file can have a changed content too, so the order matters.
        if (entry.HeadToIndexRenameDetails is { } rename)
        {
            return new("renamed", $"{rename.OldFilePath} -> {rename.NewFilePath}");
        }

        var kind = entry.State switch
        {
            var state when state.HasFlag(FileStatus.Conflicted) => "conflict",
            var state when state.HasFlag(FileStatus.NewInIndex) => "new",
            var state when state.HasFlag(FileStatus.DeletedFromIndex) => "deleted",
            var state when state.HasFlag(FileStatus.TypeChangeInIndex) => "type changed",
            _ => "changed",
        };

        return new(kind, entry.FilePath);
    }
}
