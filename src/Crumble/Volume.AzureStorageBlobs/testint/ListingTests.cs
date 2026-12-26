using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.AzureStorageBlobs.IntegrationTests;

/// <summary>The listing of a volume. Each blob here has its name as its content.</summary>
public class ListingTests(AzuriteFixture azurite)
{
    private static readonly string[] Names =
    [
        "/x",
        "tenants/a/",
        "tenants/a//x",
        "tenants/a/in/2026/1.txt",
        "tenants/a/in/2026/2.txt",
        "tenants/a/in/b c%2e/č#?.txt",
        "tenants/a/inbox/3.txt",
        "tenants/a/x",
        "tenants/ab/x",
        "x",
        "x/",
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, "", 0, 11)]
    [InlineData(null, "x", 9, 11)]
    [InlineData(null, "/", 0, 1)]
    [InlineData(null, "tenants/a", 1, 9)]
    [InlineData(null, "X", 0, 0)]
    [InlineData("tenants/a", "in/", 3, 6)]
    [InlineData("tenants/a", "in", 3, 7)]
    [InlineData("tenants/a", "in/2026/1", 3, 4)]
    [InlineData("tenants/a", "/", 2, 3)]
    [InlineData("tenants/a/in", "", 3, 6)]
    [InlineData("tenants/a", "", 2, 8)] // not the blob of the folder itself, which has no path
    public async Task A_listing_has_all_paths_that_start_with_the_text(string? rootPath, string text, int from, int to)
    {
        var container = await azurite.CreateContainerAsync(Names);
        var volume = azurite.Open(container.Name, rootPath);

        var paths = await volume.GetItems(text, Cancellation).ToArrayAsync(Cancellation);

        paths.ShouldAllBe(path => path.StartsWith(text, StringComparison.Ordinal));
        paths.Select(path => rootPath is null ? path : $"{rootPath}/{path}").ShouldBe(Names[from..to]);
    }

    [Theory]
    [InlineData(null, 11)]
    [InlineData("tenants/a", 6)]
    public async Task Each_listed_path_opens_its_own_blob(string? rootPath, int count)
    {
        var container = await azurite.CreateContainerAsync(Names);
        var volume = azurite.Open(container.Name, rootPath);
        var paths = await volume.GetItems(string.Empty, Cancellation).ToArrayAsync(Cancellation);

        paths.Length.ShouldBe(count);

        foreach (var path in paths)
        {
            using var reader = new StreamReader((await volume.GetContent(path, Cancellation)).ShouldNotBeNull(path));
            (await reader.ReadToEndAsync(Cancellation)).ShouldBe(rootPath is null ? path : $"{rootPath}/{path}");
        }
    }
}
