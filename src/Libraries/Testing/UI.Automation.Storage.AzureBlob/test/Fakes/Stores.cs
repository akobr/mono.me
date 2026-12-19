using Azure.Core;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// The stores and providers of the tests, over a FakeBlobService: no retries, so an answer is the one the test set up.
internal static class Stores
{
    public const string ContainerUrl = $"{FakeBlobService.Endpoint}/recordings";

    public static BlobClientOptions Options(FakeBlobService service)
    {
        var options = new BlobClientOptions { Transport = service };
        options.Retry.MaxRetries = 0;
        return options;
    }

    public static AzureBlobRecordingStore Store(FakeBlobService service, string containerUrl = ContainerUrl)
    {
        return new AzureBlobRecordingStore(new BlobContainerClient(new Uri(containerUrl), new FakeCredential(), Options(service)));
    }

    public static AzureBlobRecordingStoreProvider Provider(FakeBlobService service, TokenCredential? credential = null)
    {
        return new AzureBlobRecordingStoreProvider(credential, Options(service));
    }

    // The section Recording:Store:AzureBlob of the given keys below it.
    public static IConfigurationSection Section(params (string Key, string? Value)[] values)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>($"{AzureBlobStoreOptions.SectionName}:{value.Key}", value.Value)))
            .Build()
            .GetSection(AzureBlobStoreOptions.SectionName);
    }
}
