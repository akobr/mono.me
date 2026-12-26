using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.AzureStorageBlobs.UnitTests;

/// <summary>Which blob a client asks the storage for, and which paths it refuses.</summary>
public class BlobVolumeClientTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null, "in/a.txt", "/default/in/a.txt")]
    [InlineData("invoices", null, "in/a.txt", "/invoices/in/a.txt")]
    [InlineData("invoices", "tenants/a", "1.pdf", "/invoices/tenants/a/1.pdf")]
    [InlineData("invoices", "tenants/a", "/1.pdf", "/invoices/tenants/a//1.pdf")]
    [InlineData("invoices", "/tenants/a/", "in//1.pdf", "/invoices/tenants/a/in//1.pdf")]
    [InlineData("invoices", null, "a b%2e%2e/č#?", "/invoices/a%20b%252e%252e/%C4%8D%23%3F")]
    [InlineData("invoices", null, "http://example.com/a", "/invoices/http%3A//example.com/a")]
    [InlineData("$root", null, "a.txt", "/$root/a.txt")]
    public async Task A_path_is_the_name_of_a_blob_below_the_folder(string? volumeKey, string? rootPath, string path, string address)
    {
        var account = new TestAccount();
        var volume = account.Open(volumeKey, rootPath);

        (await volume.GetContent(path, Cancellation)).ShouldBeNull();
        (await volume.GetModel<string>(path, Cancellation)).ShouldBeNull();

        account.Requests.ShouldBe([address, address]);
    }

    /// <summary>
    /// A backslash and dots at the end of a part are changed by the real storage and not by Azurite, so only this test finds
    /// a client that lets them pass.
    /// </summary>
    [Theory]
    [InlineData("../other/a.txt")]
    [InlineData("in/../a.txt")]
    [InlineData("./a.txt")]
    [InlineData(@"..\other\a.txt")]
    [InlineData(@"in\a.txt")]
    [InlineData("in./a.txt")]
    public async Task A_path_that_leads_elsewhere_is_refused_by_all_methods(string path)
    {
        var account = new TestAccount();
        var volume = account.Open("invoices", "tenants/a");

        await ShouldRefuseAsync(volume, path);
        Should.Throw<ArgumentException>(() => volume.GetItems(path, Cancellation));
        Should.Throw<ArgumentException>(() => account.Open("invoices", path));

        account.Requests.ShouldBeEmpty();
    }

    /// <summary>The SDK would open <c>in/a.txt</c> for all of them but the first.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("in/a.txt.")]
    [InlineData("in/a.txt/")]
    [InlineData("in/a.txt//")]
    [InlineData("/in/a.txt")]
    public async Task A_path_that_the_storage_gives_to_another_blob_is_refused(string path)
    {
        var account = new TestAccount();

        await ShouldRefuseAsync(account.Open("invoices"), path);

        account.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/in/a.txt", "/invoices//in/a.txt")]
    [InlineData("in/a/", "/invoices/in/a/")]
    public async Task A_slash_at_an_end_needs_a_client_that_keeps_it(string path, string address)
    {
        var account = new TestAccount(trimsSlashes: false);

        await account.Open("invoices").GetContent(path, Cancellation);

        account.Requests.ShouldBe([address]);
        (await Should.ThrowAsync<ArgumentException>(() => new TestAccount().Open("invoices").GetContent(path, Cancellation)))
            .Message.ShouldContain("TrimBlobNameSlashes");
    }

    [Fact]
    public async Task A_model_that_is_null_is_refused()
    {
        var account = new TestAccount();

        await Should.ThrowAsync<ArgumentNullException>(() => account.Open("invoices").WriteModel<string?>("a", null, Cancellation));

        account.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_listing_stops_when_its_reader_is_cancelled()
    {
        var volume = new TestAccount().Open("invoices");

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in volume.GetItems("in/", CancellationToken.None).WithCancellation(new CancellationToken(canceled: true)))
            {
            }
        });
    }

    private static async Task ShouldRefuseAsync(IVolumeClient volume, string path)
    {
        using var content = new MemoryStream([1]);

        await Should.ThrowAsync<ArgumentException>(() => volume.GetContent(path, Cancellation));
        await Should.ThrowAsync<ArgumentException>(() => volume.GetModel<string>(path, Cancellation));
        await Should.ThrowAsync<ArgumentException>(() => volume.WriteContent(path, content, Cancellation));
        await Should.ThrowAsync<ArgumentException>(() => volume.WriteModel(path, 1, Cancellation));
    }
}
