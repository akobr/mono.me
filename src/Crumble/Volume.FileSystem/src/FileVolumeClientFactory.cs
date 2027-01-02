using System.IO.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>The volumes are folders, which the application has registered.</summary>
internal sealed class FileVolumeClientFactory(IFileSystem fileSystem, IOptions<VolumeMap> map, IOptions<VolumeSettings> settings) : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        var volumeKey = crumbContext.GetVolumeKey(volumeContext);
        var folder = map.Value.Find(volumeKey)?.Folder ?? throw new InvalidOperationException(
            $"The volume '{volumeKey}' has no folder. Register it with {nameof(EntryPoint.AddFileVolume)}().");
        var paths = new VolumePaths(volumeContext?.RootPath);

        // the folder of a context can have a refused name too, and then each path below it would be refused
        if (volumeContext?.RootPath is { } rootPath && !FileStorage.IsPath(rootPath))
        {
            throw new ArgumentException($"The folder '{rootPath}' cannot be one in a volume of files. For each of its parts, {FileStorage.NameRule}.", nameof(volumeContext));
        }

        return new FileVolumeClient(fileSystem, new VolumeFolder(fileSystem, folder), paths, settings.Value.SerializerOptions);
    }
}
