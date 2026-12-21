using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Storage.AzureBlob;

// The store of Recording:Store:Kind AzureBlob; the consumer registers Instance with its setup
// (IUiAutomationSetup.RecordingStoreProviders). It binds Recording:Store:AzureBlob (AzureBlobStoreOptions) and refuses it
// with every problem at once. The credential of a ContainerUrl without a SAS: the one given here, else the services'
// TokenCredential, else a DefaultAzureCredential. clientOptions: the SDK's, e.g. a transport for tests, or retries.
public sealed class AzureBlobRecordingStoreProvider(TokenCredential? credential = null, BlobClientOptions? clientOptions = null) : IRecordingStoreProvider
{
    public static AzureBlobRecordingStoreProvider Instance { get; } = new();

    public string Kind => AzureBlobRecordingStore.StoreKind;

    // The options of the section; throws InvalidOperationException with every validation error.
    public static AzureBlobStoreOptions BindOptions(IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var options = new AzureBlobStoreOptions();
        section.Bind(options);

        var errors = options.Validate((section as IConfigurationSection)?.Path ?? AzureBlobStoreOptions.SectionName);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        return options;
    }

    // The client of the container the options name: by ConnectionString, else by ContainerUrl with its SAS, else with
    // the credential (a DefaultAzureCredential when null). Throws InvalidOperationException for options that name none,
    // without the connection string or the URL's query in its message.
    public static BlobContainerClient CreateContainerClient(AzureBlobStoreOptions options, TokenCredential? credential = null, BlobClientOptions? clientOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        var errors = options.Validate(AzureBlobStoreOptions.SectionName);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            try
            {
                return new BlobContainerClient(options.ConnectionString.Trim(), options.ConnectionStringContainer()!, clientOptions);
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException or InvalidOperationException)
            {
                // Neither the SDK's message nor the exception: they might quote the secret.
                throw new InvalidOperationException($"{AzureBlobStoreOptions.SectionName}:ConnectionString is not a connection string of a storage account (e.g. DefaultEndpointsProtocol=https;AccountName=…;AccountKey=…, or UseDevelopmentStorage=true).");
            }
        }

        if (!options.TryParseUrl(out var url))
        {
            throw new InvalidOperationException($"{AzureBlobStoreOptions.SectionName}:ContainerUrl is not set.");
        }

        return AzureBlobStoreOptions.HasSas(url)
            ? new BlobContainerClient(url, clientOptions)
            : new BlobContainerClient(url, credential ?? new DefaultAzureCredential(), clientOptions);
    }

    public IRecordingStore Create(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The services' credential is asked for only when it signs in: a SAS or a connection string needs none.
        var options = BindOptions(section);
        var identity = options.SignsInWithCredential() ? credential ?? services.GetService(typeof(TokenCredential)) as TokenCredential : null;
        return new AzureBlobRecordingStore(CreateContainerClient(options, identity, clientOptions));
    }
}
