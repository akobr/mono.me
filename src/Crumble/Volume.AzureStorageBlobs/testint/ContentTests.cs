using Azure;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.AzureStorageBlobs.IntegrationTests;

public class ContentTests(AzuriteFixture azurite)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Content_can_be_written_read_and_replaced()
    {
        var container = await azurite.CreateContainerAsync();
        var volume = azurite.Open(container.Name, "in");

        await WriteAsync(volume, "a.txt", "the first content");
        await WriteAsync(volume, "a.txt", "second");

        (await ReadAsync(volume, "a.txt")).ShouldBe("second");
        (await container.GetBlobClient("in/a.txt").DownloadContentAsync(Cancellation)).Value.Content.ToString().ShouldBe("second");
    }

    [Fact]
    public async Task Content_is_written_from_the_position_of_its_stream()
    {
        var volume = azurite.Open((await azurite.CreateContainerAsync()).Name);
        using var content = new MemoryStream("the header, the body"u8.ToArray()) { Position = 12 };

        await volume.WriteContent("a.txt", content, Cancellation);

        (await ReadAsync(volume, "a.txt")).ShouldBe("the body");
    }

    [Fact]
    public async Task The_content_can_seek()
    {
        var volume = azurite.Open((await azurite.CreateContainerAsync("abcdef")).Name);

        await using var content = (await volume.GetContent("abcdef", Cancellation)).ShouldNotBeNull();
        content.CanSeek.ShouldBeTrue();
        content.Length.ShouldBe(6);
        content.Seek(-2, SeekOrigin.End);

        content.ReadByte().ShouldBe('e');
    }

    [Fact]
    public async Task An_empty_blob_is_not_a_missing_one()
    {
        var volume = azurite.Open((await azurite.CreateContainerAsync()).Name);

        await WriteAsync(volume, "empty", string.Empty);

        (await ReadAsync(volume, "empty")).ShouldBeEmpty();
        (await volume.GetContent("missing", Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task A_missing_container_is_an_error_for_all_methods()
    {
        var volume = azurite.Open("missing");

        await ShouldMissAsync(() => volume.GetContent("a", Cancellation));
        await ShouldMissAsync(() => volume.GetModel<string>("a", Cancellation));
        await ShouldMissAsync(() => WriteAsync(volume, "a", "a"));
        await ShouldMissAsync(() => volume.WriteModel("a", "a", Cancellation));
        await ShouldMissAsync(async () => await volume.GetItems("a", Cancellation).ToArrayAsync(Cancellation));

        static async Task ShouldMissAsync(Func<Task> call) =>
            (await Should.ThrowAsync<RequestFailedException>(call)).ErrorCode.ShouldBe("ContainerNotFound");
    }

    /// <summary>A crumb must not get the beginning of one version and the end of another.</summary>
    [Fact]
    public async Task Content_that_changes_before_it_is_read_is_an_error()
    {
        var volume = azurite.Open((await azurite.CreateContainerAsync("a")).Name);
        await using var content = (await volume.GetContent("a", Cancellation)).ShouldNotBeNull();

        await WriteAsync(volume, "a", "b");

        await Should.ThrowAsync<RequestFailedException>(() => content.CopyToAsync(Stream.Null, Cancellation));
    }

    /// <summary>Such a blob stands for a folder in an account with a hierarchical namespace, which Azurite does not have.</summary>
    [Theory]
    [InlineData("true", false)]
    [InlineData("false", true)]
    public async Task A_folder_is_not_an_entity(string mark, bool isEntity)
    {
        var container = await azurite.CreateContainerAsync("in/a.txt");
        await container.UploadBlobAsync("in", BinaryData.FromString(string.Empty), Cancellation);
        await container.GetBlobClient("in").SetMetadataAsync(new Dictionary<string, string> { ["hdi_isfolder"] = mark }, cancellationToken: Cancellation);
        var volume = azurite.Open(container.Name);

        await using var content = await volume.GetContent("in", Cancellation);

        (content is not null).ShouldBe(isEntity);
        (await volume.GetItems("in", Cancellation).ToArrayAsync(Cancellation)).ShouldBe(isEntity ? ["in", "in/a.txt"] : ["in/a.txt"]);

        if (!isEntity)
        {
            (await volume.GetModel<int?>("in", Cancellation)).ShouldBeNull();
        }
    }

    private static async Task WriteAsync(IVolumeClient volume, string path, string text)
    {
        using var content = BinaryData.FromString(text).ToStream();
        await volume.WriteContent(path, content, Cancellation);
    }

    private static async Task<string> ReadAsync(IVolumeClient volume, string path)
    {
        using var reader = new StreamReader((await volume.GetContent(path, Cancellation)).ShouldNotBeNull());
        return await reader.ReadToEndAsync(Cancellation);
    }
}
