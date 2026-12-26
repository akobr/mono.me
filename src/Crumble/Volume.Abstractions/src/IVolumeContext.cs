namespace _42.Crumble;

/// <summary>Where an <see cref="IVolumeClient{TContext}"/> works. It is read once, when the client is created.</summary>
public interface IVolumeContext
{
    /// <summary>
    /// Gets the key of the volume, or <see langword="null"/> for the one that a plain <see cref="IVolumeClient"/> has: the
    /// volume that started the chain of crumbs, or else <c>default</c>.
    /// </summary>
    string? VolumeKey { get; }

    /// <summary>
    /// Gets the folder that all paths are below, such as <c>tenants/a</c>, or <see langword="null"/> for the whole volume. It
    /// follows the rules of a path, and no part of it can be empty: an empty text and <c>tenants/</c> are an <see cref="ArgumentException"/>.
    /// </summary>
    /// <remarks>
    /// When a part is a value from outside, such as a context key, make sure that it has no <c>/</c>: the folder of
    /// <c>a/x</c> is inside the one of <c>a</c>.
    /// </remarks>
    string? RootPath { get; }
}
