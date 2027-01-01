namespace _42.Crumble;

public class CrumbExecutionContext : ICrumbExecutionContext
{
    /// <summary>The context key of a call outside a crumb that has no other one.</summary>
    public const string DefaultContextKey = "default";

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public string ContextKey { get; set; } = DefaultContextKey;

    public ISet<string> Flags { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    public IDictionary<string, object> Properties { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);

    /// <summary>
    /// After it, a call that was made under this context does not begin its crumb any more. An event that gives up after a while
    /// sets it, or the crumb would run later for nobody. A host of one process has to follow it. On Orleans the response timeout
    /// does the same.
    /// </summary>
    public CancellationToken TurnLimit { get; init; }
}
