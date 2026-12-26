namespace _42.Crumble;

/// <summary>Creates the volume clients of a store.</summary>
public interface IVolumeClientFactory
{
    /// <summary>
    /// Creates a client for the volume of <see cref="VolumeKeys.GetVolumeKey"/>, whose paths follow <see cref="VolumePaths"/>.
    /// </summary>
    /// <remarks>
    /// Not every client is disposed, so a client must not hold anything that needs it. Keep such things in the factory.
    /// </remarks>
    /// <param name="crumbContext">The context of the crumb that gets the client.</param>
    /// <param name="volumeContext">The volume and the folder that the crumb asks for, if it does.</param>
    IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null);
}
