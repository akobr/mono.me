using _42.Crumble.Volume.FileSystem.IntegrationTests;
using Azure.Core;
using Azure.Storage.Blobs;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>
/// The volume event on clusters whose blobs are in Azurite. The tests are in one class, because each cluster polls the
/// volumes of all crumbs and so only one can run at a time.
/// </summary>
public class VolumeEventTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_blob_starts_its_crumbs_once_also_when_all_silos_stop_and_start()
    {
        var volume = azurite.Blobs.GetBlobContainerClient("files");
        await UploadAsync(volume, "in/old.txt");

        // the storage has whole seconds, and a blob from the second of the first start is new
        await Task.Delay(TimeSpan.FromSeconds(1), Cancellation);
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs);
        await UploadAsync(volume, "in/a.txt", "b.json");
        await WaitForRunsAsync(nameof(VolumeCrumbs.All), 2);
        await WaitForRunsAsync(nameof(VolumeCrumbs.Texts), 1);

        // a crumb can run before the position of its page is stored, and a stop between the two would start it again
        var last = (await volume.GetBlobClient("b.json").GetPropertiesAsync(cancellationToken: Cancellation)).Value.CreatedOn;
        await WaitForAsync(() => cluster.IsSwept("files", last));
        await cluster.StopAsync();
        await UploadAsync(volume, "in/2026/between.txt");
        await cluster.StartAsync(azurite.Blobs);
        await WaitForRunsAsync(nameof(VolumeCrumbs.All), 3);
        await UploadAsync(volume, "in/after.txt");
        await WaitForRunsAsync(nameof(VolumeCrumbs.All), 4);
        await WaitForRunsAsync(nameof(VolumeCrumbs.Texts), 3);
        await WaitForMoreSweepsAsync();

        RunsOf(nameof(VolumeCrumbs.All)).ShouldBe(["in/a.txt", "b.json", "in/2026/between.txt", "in/after.txt"], ignoreOrder: true);
        RunsOf(nameof(VolumeCrumbs.Texts)).ShouldBe(["in/a.txt", "in/2026/between.txt", "in/after.txt"], ignoreOrder: true);
    }

    [Fact]
    public async Task Each_blob_of_many_pages_starts_its_crumb_once()
    {
        var volume = azurite.Blobs.GetBlobContainerClient("pages");
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs);
        await cluster.StopAsync();
        string[] paths = [.. CreateNames("in/", 25), .. CreateNames("out/", 11)];
        await UploadAsync(volume, [.. paths, "other"]);

        await cluster.StartAsync(azurite.Blobs);
        await WaitForRunsAsync(nameof(VolumeCrumbs.Many), paths.Length);
        await WaitForMoreSweepsAsync();

        RunsOf(nameof(VolumeCrumbs.Many)).ShouldBe(paths, ignoreOrder: true);
    }

    /// <summary>Azurite gives a blob that is overwritten a new time of creation, unlike Azure. Its metadata keep it.</summary>
    [Fact]
    public async Task A_changed_blob_starts_only_the_synchronized_crumb()
    {
        var volume = azurite.Blobs.GetBlobContainerClient("changes");
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs);
        await UploadAsync(volume, "a");
        await WaitForRunsAsync(nameof(VolumeCrumbs.New), 1);
        await WaitForRunsAsync(nameof(VolumeCrumbs.NewOrChanged), 1);

        await volume.GetBlobClient("a").SetMetadataAsync(new Dictionary<string, string> { ["author"] = "me" }, cancellationToken: Cancellation);
        await WaitForRunsAsync(nameof(VolumeCrumbs.NewOrChanged), 2);
        await WaitForMoreSweepsAsync();

        RunsOf(nameof(VolumeCrumbs.New)).ShouldBe(["a"]);
        RunsOf(nameof(VolumeCrumbs.NewOrChanged)).ShouldBe(["a", "a"]);
    }

    [Fact]
    public async Task A_container_can_be_created_after_the_silos()
    {
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs);
        await WaitForMoreSweepsAsync();

        var volume = (await azurite.Blobs.CreateBlobContainerAsync("late", cancellationToken: Cancellation)).Value;
        await UploadAsync(volume, "a");
        await WaitForRunsAsync(nameof(VolumeCrumbs.Late), 1);
        await WaitForMoreSweepsAsync();

        RunsOf(nameof(VolumeCrumbs.Late)).ShouldBe(["a"]);
    }

    /// <summary>The only silo stops in the middle of a sweep, while the storage does not answer.</summary>
    [Fact]
    public async Task A_sweep_goes_on_after_the_stop_of_the_only_silo()
    {
        var volume = azurite.Blobs.GetBlobContainerClient("stopping");
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs, silos: 1);
        await cluster.StopAsync();
        var paths = CreateNames(string.Empty, VolumeCluster.PageSize + 5);
        await UploadAsync(volume, paths);
        await Task.Delay(VolumeCluster.SettlingTime + TimeSpan.FromSeconds(1), Cancellation);

        var held = new HeldListing("stopping");
        var options = new BlobClientOptions();
        options.AddPolicy(held, HttpPipelinePosition.PerCall);
        await cluster.StartAsync(azurite.CreateClient(options), silos: 1);
        await held.Asked.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        await WaitForRunsAsync(nameof(VolumeCrumbs.Interrupted), VolumeCluster.PageSize);
        await cluster.StopAsync().WaitAsync(TimeSpan.FromSeconds(20), Cancellation);
        RunsOf(nameof(VolumeCrumbs.Interrupted)).Count().ShouldBe(VolumeCluster.PageSize);

        await cluster.StartAsync(azurite.Blobs, silos: 1);
        await WaitForRunsAsync(nameof(VolumeCrumbs.Interrupted), paths.Length);
        await WaitForMoreSweepsAsync();

        RunsOf(nameof(VolumeCrumbs.Interrupted)).ShouldBe(paths, ignoreOrder: true);
    }

    /// <summary>The volume is not the default one, and the crumb gets only the path. The second crumb runs under another context key.</summary>
    [Fact]
    public async Task A_crumb_and_the_one_it_calls_open_the_blob_that_started_them()
    {
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs);

        await azurite.Blobs.GetBlobContainerClient("scans").UploadBlobAsync("in/a.txt", BinaryData.FromString("what was scanned"), Cancellation);
        await WaitForRunsAsync(nameof(ReadingCrumbs.ReadForTenant), 1);

        RunsOf(nameof(ReadingCrumbs.Read)).ShouldBe(["in/a.txt: what was scanned"]);
        RunsOf(nameof(ReadingCrumbs.ReadForTenant)).ShouldBe(["in/a.txt: what was scanned"]);
    }

    /// <summary>The application names all its volumes, and each store has its own polling.</summary>
    [Fact]
    public async Task An_application_can_have_a_volume_in_each_store()
    {
        using var temporary = new TemporaryFolder();
        await using var cluster = new VolumeCluster();
        await cluster.StartAsync(azurite.Blobs, inbox: temporary.Volume);
        await WaitForAsync(cluster.IsInboxListed);

        await temporary.FileSystem.File.WriteAllTextAsync(temporary.FileSystem.Path.Join(temporary.Volume, "a.txt"), "from a folder", Cancellation);
        await WaitForRunsAsync(nameof(ArchivingCrumbs.Receive), 1);
        await WaitForMoreSweepsAsync();

        RunsOf(nameof(ArchivingCrumbs.Receive)).ShouldBe(["sent/a.txt: from a folder"]);
    }

    private static string[] CreateNames(string folder, int count) => [.. Enumerable.Range(0, count).Select(index => $"{folder}{index:00}.txt")];

    private static IEnumerable<string> RunsOf(string crumb) =>
        VolumeCrumbs.Runs.Where(run => run.Crumb == crumb).Select(static run => run.Path);

    private static async Task UploadAsync(BlobContainerClient volume, params string[] paths)
    {
        foreach (var path in paths)
        {
            await volume.UploadBlobAsync(path, BinaryData.FromString(path), Cancellation);
        }
    }

    private static Task WaitForRunsAsync(string crumb, int count) => WaitForAsync(() => RunsOf(crumb).Count() >= count);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }

    /// <summary>A blob that would start its crumb again does it in this time.</summary>
    private static Task WaitForMoreSweepsAsync() => Task.Delay(VolumeCluster.SettlingTime + (3 * VolumeCluster.Interval), Cancellation);
}
