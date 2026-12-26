using Microsoft.Extensions.FileSystemGlobbing;

namespace _42.Crumble;

/// <summary>Which entities of a volume a trigger is for. Without a pattern these are all.</summary>
internal sealed class VolumeFilter
{
    // The matcher works with full paths and puts a relative one below the current directory of the process. A root of its
    // own makes the result independent of that, and of a name that looks like a drive or a full path.
    private const string Root = "/volume";

    private readonly Matcher? _matcher;

    /// <param name="pattern">A glob: <c>*</c> is any text without a <c>/</c>, and <c>**</c> any number of folders.</param>
    /// <exception cref="ArgumentException">The pattern can match nothing.</exception>
    public VolumeFilter(string? pattern)
    {
        var normalized = pattern?.Replace('\\', '/').TrimStart('/');

        if (string.IsNullOrWhiteSpace(normalized))
        {
            Prefix = string.Empty;
            return;
        }

        // a "/" at the end stands for everything below
        var parts = (normalized.EndsWith('/') ? normalized[..^1] : normalized).Split('/');

        if (parts.Any(static part => part is "" or "." or ".."))
        {
            throw new ArgumentException($"The path filter '{pattern}' has an empty part, '.' or '..', and so it matches no entity.", nameof(pattern));
        }

        Prefix = normalized.Split('*')[0];
        _matcher = new Matcher(StringComparison.Ordinal).AddInclude(normalized);
    }

    /// <summary>The text that each matching path starts with.</summary>
    public string Prefix { get; }

    public bool Matches(string path) => _matcher is null || _matcher.Match(Root, $"{Root}/{path}").HasMatches;
}
