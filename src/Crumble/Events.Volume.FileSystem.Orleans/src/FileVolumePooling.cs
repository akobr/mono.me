using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Polls the volumes in folders.</summary>
internal sealed class FileVolumePooling(IGrainFactory grains, IEventRegistry registry, IOptions<VolumeMap> map) : IVolumePooling
{
    public string Store => FileStorage.StoreName;

    public void Check(string volumeKey, IEnumerable<VolumeCrumb> crumbs)
    {
        if (map.Value.Find(volumeKey)?.Folder is null)
        {
            throw new InvalidOperationException(
                $"The crumb '{crumbs.First().Event.CrumbKey}' listens to the volume '{volumeKey}', which has no folder. Register it with AddFileVolume().");
        }
    }

    public async Task StartAsync(string volumeKey)
    {
        var polling = grains.GetGrain<IFileVolumeEventPoolingGrain>(FileVolumeEventPoolingGrain.KeyPrefix + volumeKey);
        var parts = registry.GetVolumes()[volumeKey].GetParts();

        // a silo that joins during a sweep does not wait for a page
        if (!await polling.IsPooling(parts))
        {
            await polling.StartPooling(parts);
        }
    }
}
