using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Git;

/// <summary>
/// The branches and the tags of a remote, as <c>git ls-remote</c> writes them.
/// </summary>
public sealed class RemoteRefs
{
    private const string BRANCH_PREFIX = "refs/heads/";
    private const string TAG_PREFIX = "refs/tags/";

    // Git adds it to an annotated tag for the line with the commit, because the tag is an object of its own.
    private const string PEELED_SUFFIX = "^{}";

    private RemoteRefs(IReadOnlyDictionary<string, string> branches, IReadOnlyDictionary<string, string> tags)
    {
        Branches = branches;
        Tags = tags;
    }

    /// <summary>
    /// Gets the ids of the last commits by the names of the branches.
    /// </summary>
    public IReadOnlyDictionary<string, string> Branches { get; }

    /// <summary>
    /// Gets the ids of the commits by the names of the tags.
    /// </summary>
    public IReadOnlyDictionary<string, string> Tags { get; }

    public static RemoteRefs Parse(string output)
    {
        var branches = new Dictionary<string, string>(StringComparer.Ordinal);
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Split('\t') is not [var id, var name])
            {
                continue;
            }

            if (name.StartsWith(BRANCH_PREFIX, StringComparison.Ordinal))
            {
                branches[name[BRANCH_PREFIX.Length..]] = id;
            }
            else if (name.StartsWith(TAG_PREFIX, StringComparison.Ordinal))
            {
                var tag = name[TAG_PREFIX.Length..];

                // The line with the commit comes after the one with the tag, and replaces it.
                tags[tag.EndsWith(PEELED_SUFFIX, StringComparison.Ordinal) ? tag[..^PEELED_SUFFIX.Length] : tag] = id;
            }
        }

        return new RemoteRefs(branches, tags);
    }

    /// <summary>
    /// Finds the id of the commit by the full name of a branch or a tag, such as 'refs/heads/main'.
    /// </summary>
    public string? Find(string fullName)
    {
        return fullName.StartsWith(TAG_PREFIX, StringComparison.Ordinal)
            ? Tags.GetValueOrDefault(fullName[TAG_PREFIX.Length..])
            : Branches.GetValueOrDefault(fullName[BRANCH_PREFIX.Length..]);
    }
}
