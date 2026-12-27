namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The generated names that both tests gave one placeholder, and whether they are certainly the same things.
internal sealed record KnownNames(IReadOnlyList<(string Older, string Newer)> Pairs, bool AreCertain)
{
    public static KnownNames None { get; } = new([], AreCertain: false);
}
