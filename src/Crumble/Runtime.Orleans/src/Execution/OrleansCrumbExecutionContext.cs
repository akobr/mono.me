using Orleans;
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

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public string ContextKey { get; set; } = CrumbExecutionContext.DefaultContextKey;

    public ISet<string> Flags => _flags;

    public IDictionary<string, object> Properties => _properties;

    /// <summary>
    /// Creates a context with the flags and properties of Orleans' request context in the current flow, under the key
    /// <c>"default"</c>.
    /// </summary>
    /// <param name="executionId">The id of the execution, or <see langword="null"/> for a new one.</param>
    public static OrleansCrumbExecutionContext FromRequestContext(Guid? executionId = null)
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

        return new OrleansCrumbExecutionContext(flags, properties)
        {
            Id = executionId ?? Guid.CreateVersion7(),
        };
    }

    /// <summary>
    /// Creates the context of the crumb that <paramref name="grain"/> is about to run: the key is the key of the grain, and
    /// the flags and properties come from Orleans' request context, which carries them from the calling crumb.
    /// </summary>
    /// <param name="grain">The grain that the source generator wrote for the crumb.</param>
    /// <param name="executionId">The id its caller already knows, or <see langword="null"/> for a new one.</param>
    public static OrleansCrumbExecutionContext FromGrain(Grain grain, Guid? executionId = null)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.context-creation");

        // TODO: [P2] work with flags and properties in a better way if possible
        var context = FromRequestContext(executionId);
        context.ContextKey = grain.GetPrimaryKeyString();
        return context;
    }

    /// <summary>
    /// Makes the flags and properties of Orleans' request context in the current flow those of <paramref name="context"/>:
    /// removes the ones it does not have and writes the ones that are missing or have another value.
    /// </summary>
    /// <remarks>
    /// Each write of the request context copies all its entries, so an entry that already matches is left as it is: a
    /// context that has not changed since it was last written costs no write.
    /// </remarks>
    internal static void WriteToRequestContext(ICrumbExecutionContext context)
    {
        List<string>? stale = null;

        foreach (var key in RequestContext.Keys)
        {
            var isStale = key.StartsWith(FlagPrefix, StringComparison.Ordinal)
                ? !context.Flags.Contains(key[FlagPrefix.Length..])
                : key.StartsWith(PropertyPrefix, StringComparison.Ordinal)
                  && !context.Properties.ContainsKey(key[PropertyPrefix.Length..]);

            if (isStale)
            {
                (stale ??= []).Add(key);
            }
        }

        if (stale is not null)
        {
            foreach (var key in stale)
            {
                RequestContext.Remove(key);
            }
        }

        foreach (var flag in context.Flags)
        {
            var key = FlagPrefix + flag;

            if (RequestContext.Get(key) is not true)
            {
                RequestContext.Set(key, true);
            }
        }

        foreach (var property in context.Properties)
        {
            var key = PropertyPrefix + property.Key;
            var current = RequestContext.Get(key);

            if (current is null || !ReferenceEquals(current, property.Value))
            {
                RequestContext.Set(key, property.Value);
            }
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
