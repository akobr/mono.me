using _42.Platform.Storyteller.Transferring;
using Azure.Storage.Blobs;

namespace _42.Platform.Storyteller.Backend.AzureStorage.IntegrationTests;

// The purge's delete of a target's archives (spec 2026-12-06, section 11): every archive under the target's folder goes,
// and nothing of a sibling whose name starts with the target's name ("acme/web-2/" for "acme/web/"), of another
// organization or of another view stays behind or goes with it. A prefix that is not a whole folder is refused.
[Collection(AzuriteCollection.Name)]
public class ArchiveDeleteByPrefixTests(AzuriteFixture azurite)
{
    private static readonly string[] Archives =
    [
        Name("acme", "web", "default", ViewTransferKind.Export),
        Name("acme", "web", "default", ViewTransferKind.Import),
        Name("acme", "web", "staging", ViewTransferKind.Export),
        Name("acme", "web", "staging-2", ViewTransferKind.Export),
        Name("acme", "web-2", "default", ViewTransferKind.Export),
        Name("acme", "webshop", "default", ViewTransferKind.Import),
        Name("acme", "api", "default", ViewTransferKind.Export),
        Name("acme-2", "web", "default", ViewTransferKind.Export),
        Name("other", "web", "default", ViewTransferKind.Export),
    ];

    [Fact]
    public async Task DeleteByPrefix_OfAProject_RemovesItsArchives_AndKeepsEveryOther()
    {
        var (storage, container) = await StoreArchivesAsync();

        var deleted = await storage.DeleteByPrefixAsync(ViewTransferNames.GetArchivePrefix("acme", "web"), TestContext.Current.CancellationToken);

        deleted.ShouldBe(4);
        (await ListAsync(container)).ShouldBe(Archives.Where(name => !name.StartsWith("acme/web/", StringComparison.Ordinal)), ignoreOrder: true);
        (await ListAsync(container)).ShouldContain(name => name.StartsWith("acme/web-2/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteByPrefix_OfAView_RemovesOnlyThatViewsArchives()
    {
        var (storage, container) = await StoreArchivesAsync();

        var deleted = await storage.DeleteByPrefixAsync(ViewTransferNames.GetArchivePrefix("acme", "web", "staging"), TestContext.Current.CancellationToken);

        deleted.ShouldBe(1);
        (await ListAsync(container)).ShouldBe(Archives.Where(name => !name.StartsWith("acme/web/staging/", StringComparison.Ordinal)), ignoreOrder: true);
        (await ListAsync(container)).ShouldContain(name => name.StartsWith("acme/web/staging-2/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteByPrefix_OfAnOrganization_RemovesEveryProject_AndKeepsOtherOrganizations()
    {
        var (storage, container) = await StoreArchivesAsync();

        var deleted = await storage.DeleteByPrefixAsync(ViewTransferNames.GetArchivePrefix("acme"), TestContext.Current.CancellationToken);

        deleted.ShouldBe(7);
        (await ListAsync(container)).ShouldBe(Archives.Where(name => !name.StartsWith("acme/", StringComparison.Ordinal)), ignoreOrder: true);
        (await ListAsync(container)).ShouldContain(name => name.StartsWith("acme-2/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteByPrefix_Repeated_CountsNothing()
    {
        var (storage, container) = await StoreArchivesAsync();
        var prefix = ViewTransferNames.GetArchivePrefix("acme", "web");
        await storage.DeleteByPrefixAsync(prefix, TestContext.Current.CancellationToken);

        (await storage.DeleteByPrefixAsync(prefix, TestContext.Current.CancellationToken)).ShouldBe(0);
        (await ListAsync(container)).Count.ShouldBe(Archives.Length - 4);
    }

    [Fact]
    public async Task DeleteByPrefix_BeforeAnyArchiveWasStored_CountsNothing()
    {
        // the container is created by the first upload; a purge of a deployment that never exported finds none
        var container = azurite.CreateContainer();
        var storage = new AzureBlobViewArchiveStorage(container);

        (await storage.DeleteByPrefixAsync("acme/web/", TestContext.Current.CancellationToken)).ShouldBe(0);
        (await container.ExistsAsync(TestContext.Current.CancellationToken)).Value.ShouldBeFalse();
    }

    [Theory]
    [InlineData("acme/web")]
    [InlineData("acme")]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/acme/web/")]
    public async Task DeleteByPrefix_NotAWholeFolder_IsRefused_AndDeletesNothing(string prefix)
    {
        // without the trailing '/', "acme/web" would also match "acme/web-2/" and "acme/webshop/"
        var (storage, container) = await StoreArchivesAsync();

        await Should.ThrowAsync<ArgumentException>(() => storage.DeleteByPrefixAsync(prefix, TestContext.Current.CancellationToken));

        (await ListAsync(container)).ShouldBe(Archives, ignoreOrder: true);
    }

    private static string Name(string organization, string project, string view, ViewTransferKind kind)
    {
        return ViewTransferNames.GetArchiveName(organization, project, view, kind, Guid.NewGuid().ToString("N"));
    }

    // Every archive of the set, written as the transfers write them, in a container of the test's own.
    private async Task<(AzureBlobViewArchiveStorage Storage, BlobContainerClient Container)> StoreArchivesAsync()
    {
        var container = azurite.CreateContainer();
        var storage = new AzureBlobViewArchiveStorage(container);

        foreach (var name in Archives)
        {
            using var content = new MemoryStream([0x50, 0x4B, 0x05, 0x06]);
            await storage.UploadAsync(name, content, TestContext.Current.CancellationToken);
        }

        (await ListAsync(container)).Count.ShouldBe(Archives.Length);
        return (storage, container);
    }

    private static async Task<List<string>> ListAsync(BlobContainerClient container)
    {
        var names = new List<string>();

        await foreach (var blob in container.GetBlobsAsync(cancellationToken: TestContext.Current.CancellationToken))
        {
            names.Add(blob.Name);
        }

        return names;
    }
}
