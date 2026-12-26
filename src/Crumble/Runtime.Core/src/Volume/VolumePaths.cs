namespace _42.Crumble;

/// <summary>
/// Turns the paths of a volume client into the names of the entities in the volume, and back. Each store uses it, so a path
/// means the same in all of them.
/// </summary>
public sealed class VolumePaths
{
    private readonly string _root;

    /// <param name="rootPath">The folder that all paths are below: <c>tenants/a</c>, or <see langword="null"/> for the whole volume.</param>
    /// <exception cref="ArgumentException">The folder would be somewhere else, or a part of it is empty.</exception>
    public VolumePaths(string? rootPath = null)
    {
        if (rootPath is null)
        {
            _root = string.Empty;
            return;
        }

        _root = rootPath + '/';

        if (LeadsElsewhere(_root))
        {
            throw CreateException(rootPath, nameof(rootPath));
        }

        // a part is often a value, such as the key of a tenant: without it, the folder would be the one of all tenants
        if (_root.StartsWith('/') || _root.Contains("//", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The folder '{rootPath}' has an empty part: it must not start or end with a '/', or have two of them in a row.",
                nameof(rootPath));
        }
    }

    /// <summary>Gets the name of the entity with this path.</summary>
    /// <exception cref="ArgumentException">The path is empty, or it would lead to another entity.</exception>
    public string GetName(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return LeadsElsewhere(path + '/') ? throw CreateException(path, nameof(path)) : _root + path;
    }

    /// <summary>Gets the text that the names of all entities start with whose paths start with this one.</summary>
    /// <remarks>
    /// The last part can end with a dot, because it is only the beginning of a name. So compare names with this text, and do
    /// not open it as a folder: with <c>..</c> that would lead out of the folder of the client, or out of the volume.
    /// </remarks>
    /// <exception cref="ArgumentException">The path would lead to another folder.</exception>
    public string GetPrefix(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return LeadsElsewhere(path) ? throw CreateException(path, nameof(path)) : _root + path;
    }

    /// <summary>Gets the path of an entity, whose name starts with a text of <see cref="GetPrefix"/>.</summary>
    public string GetPath(string name) => name[_root.Length..];

    /// <summary>
    /// Azure resolves <c>.</c> and <c>..</c>, takes a <c>\</c> for a <c>/</c>, and drops the dots at the end of a part. So
    /// does the file system of Windows.
    /// </summary>
    private static bool LeadsElsewhere(string closedParts)
    {
        return closedParts.Contains('\\') || closedParts.Contains("./", StringComparison.Ordinal);
    }

    private static ArgumentException CreateException(string path, string parameter)
    {
        return new ArgumentException(
            $"The path '{path}' would lead somewhere else in the volume or out of it: it must not have a '\\', or a part that ends with a '.'.",
            parameter);
    }
}
