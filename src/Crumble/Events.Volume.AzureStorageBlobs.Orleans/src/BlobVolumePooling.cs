using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

/// <summary>Polls the volumes in Azure Blob Storage.</summary>
internal sealed class BlobVolumePooling(IGrainFactory grains, IServiceProvider services) : IVolumePooling
{
    public string Store => BlobStorage.StoreName;

    public void Check(string volumeKey, IEnumerable<VolumeCrumb> crumbs)
    {
        if (!BlobStorage.IsContainerName(volumeKey))
        {
            throw new InvalidOperationException(
                $"The crumb '{crumbs.First().Event.CrumbKey}' listens to the volume '{volumeKey}', which cannot be the name of an Azure Storage container: "
                + $"{BlobStorage.ContainerNameRule}.");
        }

        // the grain does without it, because it can be on a silo that has no volume events
        services.GetRequiredService<BlobServiceClient>();
    }

    public async Task StartAsync(string volumeKey)
    {
        var polling = grains.GetGrain<IVolumeEventPoolingGrain>(VolumeEventPoolingGrain.KeyPrefix + volumeKey);

        // a silo that joins during a sweep does not wait for a page
        if (!await polling.IsPooling())
        {
            await polling.StartPooling();
        }
    }
}
