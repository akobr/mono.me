using System;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.Versioning;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// Writes and reads what a release commit of <c>mrepo release</c> releases: <c>release: release of Monorepo/v.1.2.0</c>.
/// </summary>
internal static partial class ReleaseCommit
{
    public const string TYPE = "release";

    // The end is the number of the pull request that GitHub adds to a squashed commit. NonBacktracking: the time to match stays
    // linear, whatever somebody writes into a commit.
    [GeneratedRegex(@"release of (?:(?<name>\S.*)/)?v\.\d\S*(?:\s+\(#\d+\))?\s*\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex SubjectRegex { get; }

    // The same with the exact start, because a tag cannot be corrected later.
    [GeneratedRegex(@"\Arelease: release of (?<tag>(?:\S.*/)?v\.(?<version>\d\S*))(?:\s+\(#\d+\))?\s*\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex ExactSubjectRegex { get; }

    /// <summary>
    /// Creates the message of a release commit.
    /// </summary>
    public static string CreateMessage(string tag)
    {
        return $"{TYPE}: release of {tag}";
    }

    /// <summary>
    /// Finds the tag that belongs to a release commit.
    /// </summary>
    /// <returns>The name of the tag; null when this is no release commit, or git does not allow the name.</returns>
    public static string? FindTag(string subject)
    {
        var match = ExactSubjectRegex.Match(subject);
        var tag = match.Groups["tag"].Value;

        var isTag = match.Success
            && VersionText.TryParse(match.Groups["version"].Value, out _)
            && Reference.IsValidName($"refs/tags/{tag}");

        return isTag ? tag : null;
    }

    /// <summary>
    /// Finds the released item.
    /// </summary>
    /// <returns>The item; null when the subject names none.</returns>
    public static RepositoryItem? FindItem(string subject, RepositoryItems items)
    {
        var match = SubjectRegex.Match(subject);

        if (!match.Success)
        {
            return null;
        }

        var name = match.Groups["name"];

        // The name of a release has no 'src/'.
        return name.Success
            ? items.Find($"{Constants.SOURCE_DIRECTORY_NAME}/{name.Value}") ?? items.Find(name.Value)
            : items.Find(RepositoryPath.ROOT);
    }

    /// <summary>
    /// Determines whether an item is released together with another one above it: when it has no version of its own.
    /// </summary>
    public static bool IsReleasedWith(string item, string releasedItem, ICommitSnapshot snapshot)
    {
        if (!RepositoryPath.IsAtOrBelow(item, releasedItem))
        {
            return false;
        }

        for (var folder = item; folder != releasedItem && folder.Length > 0; folder = RepositoryPath.GetFolder(folder))
        {
            if (snapshot.HasFile($"{folder}/{Constants.VERSION_FILE_NAME}"))
            {
                return false;
            }
        }

        return true;
    }
}
