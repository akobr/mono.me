using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.IntegrationTests;

// The store against a real container: explicit, so only a run that asks for it (--explicit on, or only) touches one, and
// skipped even then unless AZUREBLOB_STORE_TESTS_CONTAINER_URL names the container. The variables are the test's own, not
// the UITESTS_Recording__Store__* of the suites, so a shell set up for a suite's run never writes here by accident. It
// signs in by a SAS in the URL, by DefaultAzureCredential (e.g. after az login, with Storage Blob Data Contributor), or by
// AZUREBLOB_STORE_TESTS_CONNECTION_STRING, and writes a set of its own under azure-blob-store-tests/, which it removes
// again when the role allows it:
// AZUREBLOB_STORE_TESTS_CONTAINER_URL=https://<account>.blob.core.windows.net/<container> dotnet test --project src/Libraries/Testing/UI.Automation.Storage.AzureBlob/testint --explicit only
public sealed class AzureBlobContainerTests
{
    public const string ContainerUrlVariable = "AZUREBLOB_STORE_TESTS_CONTAINER_URL";

    public const string ConnectionStringVariable = "AZUREBLOB_STORE_TESTS_CONNECTION_STRING";

    [Fact(Explicit = true)]
    public async Task RealContainer_PutsListsAndOpens_AndNeverOverwrites()
    {
        var containerUrl = Environment.GetEnvironmentVariable(ContainerUrlVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(containerUrl), $"{ContainerUrlVariable} names no container: the test of a real container is skipped.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var section = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{AzureBlobStoreOptions.SectionName}:ContainerUrl"] = containerUrl,
                [$"{AzureBlobStoreOptions.SectionName}:ConnectionString"] = Environment.GetEnvironmentVariable(ConnectionStringVariable),
            })
            .Build()
            .GetSection(AzureBlobStoreOptions.SectionName);
        var store = AzureBlobRecordingStoreProvider.Instance.Create(new NoServices(), section);
        var folder = $"azure-blob-store-tests/{DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..8]}";
        var path = $"{folder}/case-TST-1-20261219-3a6b6db.timeline.json";

        try
        {
            await store.PutAsync(path, Text("{\"steps\":[]}"), "application/json", cancellationToken);
            var conflict = await Should.ThrowAsync<RecordingStoreConflictException>(() => store.PutAsync(path, Text("later"), "application/json", cancellationToken));
            var files = await store.ListAsync($"{folder}/case-", cancellationToken);
            await using var content = await store.OpenAsync(path, cancellationToken);
            using var reader = new StreamReader(content);

            conflict.Path.ShouldBe(path);
            files.ShouldHaveSingleItem().Path.ShouldBe(path);
            files[0].Size.ShouldBe(12);
            (await reader.ReadToEndAsync(cancellationToken)).ShouldBe("{\"steps\":[]}");
            await Should.ThrowAsync<FileNotFoundException>(() => store.OpenAsync($"{folder}/missing.webm", cancellationToken));
        }
        finally
        {
            // The store has no deletes; the client of its container does, when the role allows it.
            await TryDeleteAsync(AzureBlobRecordingStoreProvider.BindOptions(section), path, cancellationToken);
        }
    }

    private static async Task TryDeleteAsync(AzureBlobStoreOptions options, string path, CancellationToken cancellationToken)
    {
        try
        {
            await AzureBlobRecordingStoreProvider.CreateContainerClient(options).GetBlobClient(path).DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is Azure.RequestFailedException or Azure.Identity.AuthenticationFailedException or OperationCanceledException)
        {
            // A reader's role, or a policy that keeps the blob: a lifecycle rule of the container removes it.
        }
    }

    private static MemoryStream Text(string text)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    }

    // Services without a TokenCredential, so the store signs in with DefaultAzureCredential.
    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return null;
        }
    }
}
