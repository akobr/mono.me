using Azure.Core;
using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Azurite;
using Xunit;

[assembly: AssemblyFixture(typeof(_42.Crumble.Volume.AzureStorageBlobs.IntegrationTests.AzuriteFixture))]

namespace _42.Crumble.Volume.AzureStorageBlobs.IntegrationTests;

/// <summary>Azurite in a container (needs Docker), whose listings have pages of two blobs.</summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    // The SDK can ask for a newer version of the storage API than the emulator knows.
    private readonly AzuriteContainer _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0")
        .WithInMemoryPersistence()
        .WithCommand("--skipApiVersionCheck")
        .Build();

    private int _count;

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>A new container, with a blob for each name that has the name as its content.</summary>
    public async Task<BlobContainerClient> CreateContainerAsync(params string[] names)
    {
        var response = await CreateAccount().CreateBlobContainerAsync($"volume-{Interlocked.Increment(ref _count)}");

        foreach (var name in names)
        {
            await response.Value.UploadBlobAsync(name, BinaryData.FromString(name));
        }

        return response.Value;
    }

    /// <summary>The client that a crumb gets for this volume and folder.</summary>
    public IVolumeClient Open(string volumeKey, string? rootPath = null, Action<VolumeSettings>? configure = null)
    {
        using var services = new ServiceCollection()
            .AddSingleton(CreateAccount())
            .AddSingleton(new Folder(volumeKey, rootPath))
            .AddCrumble()
            .AddBlobVolumes(configure)
            .BuildServiceProvider(validateScopes: true);
        using var crumb = services.CreateScope();
        return crumb.ServiceProvider.GetRequiredService<IVolumeClient<Folder>>();
    }

    private BlobServiceClient CreateAccount()
    {
        var options = new BlobClientOptions { TrimBlobNameSlashes = false };
        options.AddPolicy(new SmallPages(), HttpPipelinePosition.PerCall);
        return new BlobServiceClient(_container.GetConnectionString(), options);
    }

    private sealed record Folder(string? VolumeKey, string? RootPath) : IVolumeContext;
}
