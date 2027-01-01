namespace _42.Crumble;

/// <summary>
/// Starts the crumb for each new entity of a volume, such as a blob. The crumb takes a <see cref="string"/>, the path of the
/// entity in the volume, and opens it with an <see cref="IVolumeClient"/>.
/// </summary>
/// <remarks>
/// With <see cref="CrumbAttribute.IsSingleAndSynchronized"/> it starts for changed entities too. Nothing waits for the crumb.
/// When it fails, a second try is not promised.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class VolumeEventAttribute : EventAttribute
{
    /// <summary>The name of the volume. Without one it is <c>default</c>.</summary>
    public string? VolumeKey { get; set; }

    /// <summary>
    /// A glob over the whole path of an entity. <c>*</c> is any text without a <c>/</c>, <c>**</c> any number of folders, and
    /// a <c>/</c> at the end means everything below. Upper and lower case differ. Without a filter it is every entity.
    /// </summary>
    public string? PathFilter { get; set; }
}
