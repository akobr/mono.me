using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// A commit of a range.
/// </summary>
public sealed class RangeCommit
{
    private readonly HashSet<string> _files;

    public RangeCommit(string id, string subject, string message, string? type, IEnumerable<string> files)
    {
        Id = id;
        Subject = subject;
        Message = message;
        Type = type;
        _files = new HashSet<string>(files, StringComparer.Ordinal);
    }

    public string Id { get; }

    public string Subject { get; }

    public string Message { get; }

    /// <summary>
    /// Gets the type of a conventional commit; null for any other commit.
    /// </summary>
    public string? Type { get; }

    /// <summary>
    /// Gets the files the commit touched; of a merge commit only the ones that it changed itself.
    /// </summary>
    public IReadOnlyCollection<string> Files => _files;

    public bool HasFile(string file)
    {
        return _files.Contains(file);
    }
}
