namespace _42.Crumble;

/// <summary>Which volume a crumb works in.</summary>
public static class VolumeKeys
{
    /// <summary>The volume of an event or of a client that names none.</summary>
    public const string Default = "default";

    /// <summary>
    /// The property of an execution context with the volume that started the chain of crumbs. The polling of the
    /// volume sets it, and it travels along the chain, as the path does that a crumb passes on.
    /// </summary>
    public const string PropertyName = "#Crumble.Exec.VolumeKey";

    /// <summary>
    /// Gets the volume that <paramref name="volumeContext"/> names, or else the one that started the chain of crumbs, or
    /// else <see cref="Default"/>.
    /// </summary>
    public static string GetVolumeKey(this ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        return volumeContext?.VolumeKey
            ?? (crumbContext.Properties.TryGetValue(PropertyName, out var volumeKey) ? volumeKey as string : null)
            ?? Default;
    }
}
