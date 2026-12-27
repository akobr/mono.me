using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

internal static class ServiceCollectionExtensions
{
    /// <summary>Makes the application one that has only the client for tables.</summary>
    public static IServiceCollection RemoveBlobs(this IServiceCollection services) => services.RemoveAll<BlobServiceClient>();
}
