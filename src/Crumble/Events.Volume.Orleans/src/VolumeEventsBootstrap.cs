using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// Starts the polling of the volumes of this silo's crumbs when the silo is active. When that fails, the silo does not
/// start. Orleans finds this in the container, while it ignores an <see cref="IStartupTask"/> there.
/// </summary>
internal sealed class VolumeEventsBootstrap(IEventRegistry registry, IOptions<VolumeMap> map, IEnumerable<IVolumePooling> stores)
    : ILifecycleParticipant<ISiloLifecycle>
{
    public void Participate(ISiloLifecycle lifecycle)
    {
        lifecycle.Subscribe<VolumeEventsBootstrap>(ServiceLifecycleStage.Active, _ => StartAsync());
    }

    private async Task StartAsync()
    {
        var polled = new List<(string VolumeKey, IVolumePooling Pooling)>();

        foreach (var volume in registry.GetVolumes())
        {
            var pooling = GetPooling(volume.Key, volume.First().Event.CrumbKey);
            pooling.Check(volume.Key, volume);
            polled.Add((volume.Key, pooling));
        }

        foreach (var (volumeKey, pooling) in polled)
        {
            await pooling.StartAsync(volumeKey);
        }
    }

    private IVolumePooling GetPooling(string volumeKey, string crumbKey)
    {
        var volume = map.Value.Find(volumeKey) ?? throw new InvalidOperationException(
            $"The crumb '{crumbKey}' listens to the volume '{volumeKey}', which has no store. Register it, for example with AddFileVolume() or AddBlobVolume(). An application that has all its volumes in Azure Blob Storage calls AddBlobVolumes() instead.");

        return stores.FirstOrDefault(pooling => pooling.Store == volume.Store) ?? throw new InvalidOperationException(
            $"The crumb '{crumbKey}' listens to the volume '{volumeKey}' in the store '{volume.Store}', whose events are not turned on, so it would never start. Turn them on, with AddFileVolumeEvents() or AddBlobVolumeEvents().");
    }
}
