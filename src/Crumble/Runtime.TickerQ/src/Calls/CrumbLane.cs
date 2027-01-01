namespace _42.Crumble;

/// <summary>The calls of a crumb under one context key that do not all run at once, in the order in which they were made.</summary>
/// <param name="crumbKey">The key of the crumb.</param>
/// <param name="contextKey">The key that it runs under.</param>
/// <param name="capacity">How many of them run at the same time: one of a synchronised crumb.</param>
internal sealed class CrumbLane(string crumbKey, string contextKey, int capacity)
{
    public string CrumbKey => crumbKey;

    public string ContextKey => contextKey;

    public bool HasPlace => Calls.Count < capacity;

    /// <summary>The ones that run, and after them the ones that wait.</summary>
    public LinkedList<CrumbCall> Calls { get; } = [];

    /// <summary>The ones that can run.</summary>
    public IEnumerable<CrumbCall> First => Calls.Take(capacity);

    /// <summary>The last one that can run, or <see langword="null"/> when more could.</summary>
    public CrumbCall? LastOfFirst => HasPlace ? null : Calls.ElementAt(capacity - 1);
}
