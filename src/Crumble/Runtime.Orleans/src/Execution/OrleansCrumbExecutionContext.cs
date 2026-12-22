using Orleans.Runtime;

namespace _42.Crumble;

public class OrleansCrumbExecutionContext : ICrumbExecutionContext
{
    internal const string FlagPrefix = "#Crumble.Flag.";
    internal const string PropertyPrefix = "#Crumble.Prop.";

    private readonly ObservableHashSet<string> _flags;
    private readonly ObservableDictionary<string, object> _properties;

    public OrleansCrumbExecutionContext()
    {
        _flags = new(StringComparer.Ordinal);
        _properties = new(StringComparer.Ordinal);
        InitializeRequestContextHandlers();
    }

    public OrleansCrumbExecutionContext(
        IEnumerable<string> flags,
        IEnumerable<KeyValuePair<string, object>> properties)
    {
        _flags = new(flags, StringComparer.Ordinal);
        _properties = new(properties, StringComparer.Ordinal);
        InitializeRequestContextHandlers();
    }

    public Guid Id { get; } = Guid.CreateVersion7();

    public string ContextKey { get; set; } = "default";

    public ISet<string> Flags => _flags;

    public IDictionary<string, object> Properties => _properties;

    /// <summary>
    /// Creates a context with the flags and properties of Orleans' request context in the current flow, under the key
    /// <c>"default"</c>.
    /// </summary>
    public static OrleansCrumbExecutionContext FromRequestContext()
    {
        var flags = new List<string>();
        var properties = new List<KeyValuePair<string, object>>();

        foreach (var (key, value) in RequestContext.Entries)
        {
            if (key.StartsWith(FlagPrefix, StringComparison.Ordinal))
            {
                flags.Add(key[FlagPrefix.Length..]);
            }
            else if (key.StartsWith(PropertyPrefix, StringComparison.Ordinal))
            {
                properties.Add(new(key[PropertyPrefix.Length..], value));
            }
        }

        return new OrleansCrumbExecutionContext(flags, properties);
    }

    /// <summary>
    /// Makes the flags and properties of Orleans' request context in the current flow those of <paramref name="context"/>:
    /// removes the ones it does not have and writes the ones it has.
    /// </summary>
    internal static void WriteToRequestContext(ICrumbExecutionContext context)
    {
        var stale = RequestContext.Keys
            .Where(k => k.StartsWith(FlagPrefix, StringComparison.Ordinal)
                        || k.StartsWith(PropertyPrefix, StringComparison.Ordinal))
            .ToList();

        foreach (var key in stale)
        {
            RequestContext.Remove(key);
        }

        foreach (var flag in context.Flags)
        {
            RequestContext.Set(FlagPrefix + flag, true);
        }

        foreach (var property in context.Properties)
        {
            RequestContext.Set(PropertyPrefix + property.Key, property.Value);
        }
    }

    private void InitializeRequestContextHandlers()
    {
        _flags.ItemAdded += flag => { RequestContext.Set(FlagPrefix + flag, true); };
        _flags.ItemRemoved += flag => { RequestContext.Remove(FlagPrefix + flag); };

        _properties.ItemAdded += (key, value) => { RequestContext.Set(PropertyPrefix + key, value); };
        _properties.ItemUpdated += (key, _, newValue) => { RequestContext.Set(PropertyPrefix + key, newValue); };
        _properties.ItemRemoved += (key, _) => { RequestContext.Remove(PropertyPrefix + key); };
    }
}
