using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>Crumbs that work with the files of their volume.</summary>
public class FileAccessTests
{
    [Fact]
    public async Task A_crumb_reads_its_file_and_writes_one_that_starts_the_next_crumb()
    {
        await using var cluster = new FileCluster();
        await cluster.StartAsync("scans");

        cluster.Write("scans", "in/2026/a", "what was scanned");

        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.Archive), 1)).ShouldBe(["out/2026/a.json: in/2026/a what was scanned"]);
        cluster.FileSystem.Directory.GetFiles(cluster.GetPath("scans", "out/2026")).ShouldHaveSingleItem();
    }
}
