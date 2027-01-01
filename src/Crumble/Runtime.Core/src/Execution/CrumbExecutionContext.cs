namespace _42.Crumble;

public class CrumbExecutionContext : ICrumbExecutionContext
{
    /// <summary>The context key of a call outside a crumb that has no other one.</summary>
    public const string DefaultContextKey = "default";

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public string ContextKey { get; set; } = DefaultContextKey;

    public ISet<string> Flags { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    public IDictionary<string, object> Properties { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
}
