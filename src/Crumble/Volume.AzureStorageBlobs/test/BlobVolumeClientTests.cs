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
    [InlineData("invoices", "tenants/a", "in//1.pdf", "/invoices/tenants/a/in//1.pdf")]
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

    /// <summary>
    /// With an exception out of the call itself, a crumb that writes several entities at the same time would end while the
    /// other writes go on.
    /// </summary>
    [Fact]
    public async Task A_call_that_is_refused_is_a_failed_task()
    {
        var volume = new TestAccount().Open("invoices");
        using var content = new MemoryStream([1]);

        Task[] calls =
        [
            volume.GetContent("../a", Cancellation),
            volume.GetModel<string>("../a", Cancellation),
            volume.WriteContent("../a", content, Cancellation),
            volume.WriteModel("../a", 1, Cancellation),
            volume.WriteModel<string?>("a", null, Cancellation),
        ];

        foreach (var call in calls)
        {
            await Should.ThrowAsync<ArgumentException>(() => call);
        }
    }

    /// <summary>The constructor of a crumb is such a caller. A client that needs this turn to finish would never do so.</summary>
    [Fact]
    public async Task A_caller_that_holds_the_turn_of_its_grain_can_wait_for_each_call()
    {
        var volume = new TestAccount { Names = ["a"] }.Open("invoices");
        using var content = new MemoryStream([1]);
        (string Name, Func<Task> Start)[] calls =
        [
            ("GetContent", () => volume.GetContent("a", Cancellation)),
            ("GetModel", () => volume.GetModel<string>("a", Cancellation)),
            ("WriteContent", () => volume.WriteContent("a", content, Cancellation)),
            ("WriteModel", () => volume.WriteModel("a", 1, Cancellation)),
            ("GetItems", () => ReadAsync(volume.GetItems("a", Cancellation))),
        ];

        var finished = await Task.WhenAll(calls.Select(call => TakeOnlyTurn(() => Finishes(call.Start()))));

        calls.Where((_, index) => !finished[index]).Select(call => call.Name).ShouldBeEmpty();

        static Task<bool> TakeOnlyTurn(Func<bool> caller)
        {
            var grain = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
            return grain.StartNew(caller, Cancellation);
        }

        // the account finds no blob, so a call can also fail
        static bool Finishes(Task call) => Task.WaitAny([call], TimeSpan.FromSeconds(10)) == 0;

        // not with ToArrayAsync(), which needs the turn itself
        static async Task ReadAsync(IAsyncEnumerable<string> items)
        {
            await foreach (var _ in items.ConfigureAwait(false))
            {
            }
        }
    }

    [Fact]
    public async Task A_model_that_is_null_is_refused()
    {
        var account = new TestAccount();

        await Should.ThrowAsync<ArgumentNullException>(() => account.Open("invoices").WriteModel<string?>("a", null, Cancellation));

        account.Requests.ShouldBeEmpty();
    }

    /// <summary>
    /// An account with a hierarchical namespace takes <c>//</c> for <c>/</c>, so it gives names that do not start with the
    /// text. Azurite never does this.
    /// </summary>
    [Theory]
    [InlineData("", new[] { "1.pdf", "in/2.pdf" })]
    [InlineData("in/", new[] { "in/2.pdf" })]
    [InlineData("/", new string[0])]
    [InlineData("in//", new string[0])]
    public async Task A_listing_has_only_paths_that_start_with_the_text(string text, string[] expected)
    {
        var account = new TestAccount { Names = ["tenants/a/1.pdf", "tenants/a/in/2.pdf"] };

        (await account.Open("invoices", "tenants/a").GetItems(text, Cancellation).ToArrayAsync(Cancellation)).ShouldBe(expected);
    }

    [Fact]
    public async Task A_cancelled_call_does_not_reach_the_storage()
    {
        var account = new TestAccount();
        var volume = account.Open("invoices");
        var cancelled = new CancellationToken(canceled: true);
        using var content = new MemoryStream([1]);

        await Should.ThrowAsync<OperationCanceledException>(() => volume.GetContent("a", cancelled));
        await Should.ThrowAsync<OperationCanceledException>(() => volume.GetModel<string>("a", cancelled));
        await Should.ThrowAsync<OperationCanceledException>(() => volume.WriteContent("a", content, cancelled));
        await Should.ThrowAsync<OperationCanceledException>(() => volume.WriteModel("a", 1, cancelled));
        await Should.ThrowAsync<OperationCanceledException>(async () => await volume.GetItems("a", cancelled).ToArrayAsync(Cancellation));

        account.Requests.ShouldBeEmpty();
    }

    /// <summary>Nobody would see that the content is missing in the storage.</summary>
    [Fact]
    public async Task A_stream_that_was_not_set_back_is_refused()
    {
        var account = new TestAccount();
        using var content = new MemoryStream();
        content.WriteByte(1);

        await Should.ThrowAsync<ArgumentException>(() => account.Open("invoices").WriteContent("a", content, Cancellation));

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
