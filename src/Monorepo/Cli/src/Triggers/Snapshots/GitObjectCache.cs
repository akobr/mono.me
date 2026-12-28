using System;
using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// What was read from git objects for the last two commits. Neighbours share nearly all folders and files, and the id of an object
/// says what is in it, so the next commit reads only what is new. Older commits are forgotten, so the size does not grow with the
/// number of commits.
/// </summary>
/// <remarks>
/// Nothing here may know its path: two folders, or two files, with the same content are one object.
/// </remarks>
public sealed class GitObjectCache(IRepository repository)
{
    private Dictionary<(ObjectId Id, Type Meaning), object> _previous = [];
    private Dictionary<(ObjectId Id, Type Meaning), object> _current = [];

    /// <summary>
    /// Begins with the next commit, and forgets what the last one did not use.
    /// </summary>
    public void StartCommit()
    {
        (_previous, _current) = (_current, _previous);
        _current.Clear();
    }

    /// <summary>
    /// Gets the entries of a folder.
    /// </summary>
    public IReadOnlyList<GitEntry> GetEntries(ObjectId tree)
    {
        return GetOrRead(tree, id => Find<Tree>(id).Select(entry => new GitEntry(entry.Name, entry.TargetType, entry.Target.Id)).ToArray());
    }

    /// <summary>
    /// Gets what a file means. A file can be read as several things, but every type is made from the text in only one way.
    /// </summary>
    public T Read<T>(ObjectId blob, Func<string, T> parse)
        where T : class
    {
        return GetOrRead(blob, id => parse(Find<Blob>(id).GetContentText()));
    }

    // The lookup of an object that is missing, as in a partial clone, returns nothing. Every other way to read one throws this.
    private T Find<T>(ObjectId id)
        where T : GitObject
    {
        return repository.Lookup<T>(id) ?? throw new NotFoundException($"The object {id} is missing.");
    }

    private T GetOrRead<T>(ObjectId id, Func<ObjectId, T> read)
        where T : class
    {
        var key = (id, typeof(T));

        if (_current.TryGetValue(key, out var known))
        {
            return (T)known;
        }

        var value = _previous.TryGetValue(key, out known) ? (T)known : read(id);
        _current.Add(key, value);
        return value;
    }
}
