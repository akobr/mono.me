namespace _42.Crumble;

/// <summary>The crumbs of the application by their key. The generated <c>AddCrumbs()</c> of each library adds its own.</summary>
public sealed class TickerQCrumbOptions
{
    private readonly Dictionary<string, TickerQCrumb> _crumbs = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, TickerQCrumb> Crumbs => _crumbs;

    /// <summary>Adds a crumb. Adding the same one again, as a second <c>AddCrumbs()</c> does, changes nothing.</summary>
    /// <exception cref="InvalidOperationException">Another crumb has the same key.</exception>
    public void RegisterCrumb(string crumbKey, TickerQCrumb crumb)
    {
        ArgumentException.ThrowIfNullOrEmpty(crumbKey);
        ArgumentNullException.ThrowIfNull(crumb);

        if (!_crumbs.TryAdd(crumbKey, crumb) && _crumbs[crumbKey] != crumb)
        {
            throw new InvalidOperationException($"Two crumbs have the key '{crumbKey}'. Give one of them another one in its [Crumb].");
        }
    }
}
