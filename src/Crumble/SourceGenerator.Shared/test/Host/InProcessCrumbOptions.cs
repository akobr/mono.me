namespace _42.Crumble.InProcess;

/// <summary>The crumbs of this host by their key. The generated <c>AddCrumbs()</c> fills it.</summary>
public sealed class InProcessCrumbOptions
{
    private readonly Dictionary<string, InProcessCrumb> _crumbs = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, InProcessCrumb> Crumbs => _crumbs;

    public void RegisterCrumb(string crumbKey, InProcessCrumb crumb) => _crumbs[crumbKey] = crumb;
}
