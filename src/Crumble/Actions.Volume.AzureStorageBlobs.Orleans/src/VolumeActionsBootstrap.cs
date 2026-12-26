using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

/// <summary>
/// Starts the polling of the volumes of this silo's crumbs when the silo is active. When that fails, the silo does not
/// start. Orleans finds this in the container, while it ignores an <see cref="IStartupTask"/> there.
/// </summary>
internal sealed class VolumeActionsBootstrap(IActionRegistry registry, IGrainFactory grains, IServiceProvider services)
    : ILifecycleParticipant<ISiloLifecycle>
{
    public void Participate(ISiloLifecycle lifecycle)
    {
        lifecycle.Subscribe<VolumeActionsBootstrap>(ServiceLifecycleStage.Active, _ => StartAsync());
    }

    private async Task StartAsync()
    {
        var volumes = registry.GetVolumes();

        if (volumes.Count == 0)
        {
            return;
        }

        foreach (var volume in volumes)
        {
            Volumes.ThrowIfNotContainerName(volume.Key, volume.First().Trigger.CrumbKey);
        }

        // the grain does without it, because it can be on a silo that has no volume actions
        services.GetRequiredService<BlobServiceClient>();

        foreach (var volume in volumes)
        {
            var polling = grains.GetGrain<IVolumeActionPoolingGrain>(VolumeActionPoolingGrain.KeyPrefix + volume.Key);

            // a silo that joins during a sweep does not wait for a page
            if (!await polling.IsPooling())
            {
                await polling.StartPooling();
            }
        }
    }
}
