using Azure.Storage.Blobs;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>The volumes are the containers of the application's storage account.</summary>
internal sealed class BlobVolumeClientFactory(BlobServiceClient account, IOptions<VolumeSettings> settings) : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        var volumeKey = crumbContext.GetVolumeKey(volumeContext);

        if (!BlobStorage.IsContainerName(volumeKey))
        {
            throw new InvalidOperationException(
                $"The volume '{volumeKey}' cannot be the name of an Azure Storage container: {BlobStorage.ContainerNameRule}.");
        }

        var container = account.GetBlobContainerClient(volumeKey);

        // for some addresses of an emulator the SDK takes the account for the container, and would open blobs elsewhere
        if (container.Name != volumeKey)
        {
            // without the parts that can have a secret: a password or a SAS token
            var address = account.Uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);

            throw new InvalidOperationException(
                $"The Azure SDK cannot work with the address '{address}': it takes '{container.Name}' for the name of the container '{volumeKey}'. "
                + "Behind a host name the storage emulator needs its default port 10000, and with an IPv4 address it can have any.");
        }

        return new BlobVolumeClient(container, new VolumePaths(volumeContext?.RootPath), settings.Value.SerializerOptions);
    }
}
