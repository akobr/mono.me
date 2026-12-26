namespace _42.Crumble;

/// <summary>Where an <see cref="IVolumeClient{TContext}"/> works. It is read once, when the client is created.</summary>
public interface IVolumeContext
{
    /// <summary>
    /// Gets the key of the volume, or <see langword="null"/> for the one that a plain <see cref="IVolumeClient"/> has: the
    /// volume that started the chain of crumbs, or else <c>default</c>.
    /// </summary>
    string? VolumeKey { get; }

    /// <summary>Gets the folder that all paths are below, or <see langword="null"/> for the whole volume.</summary>
    string? RootPath { get; }
}
