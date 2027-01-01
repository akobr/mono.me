namespace _42.Crumble;

/// <summary>Where a volume of the application is.</summary>
/// <param name="VolumeKey">The key of the volume, as in <see cref="VolumeEventAttribute.VolumeKey"/>.</param>
/// <param name="Store">The name of the store that the volume is in.</param>
/// <param name="Folder">Where the volume is in this store, when the key alone does not say it.</param>
public sealed record VolumeRegistration(string VolumeKey, string Store, string? Folder = null)
{
    public override string ToString() => Folder is null ? Store : $"{Store} ({Folder})";
}
