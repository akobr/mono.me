using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>A file that another program has open.</summary>
public class FileLockTests
{
    /// <summary>The lock is one of Windows, and .NET has the same for its programs on Linux.</summary>
    [Fact]
    public async Task A_file_that_is_still_written_waits_for_the_end()
    {
        await using var cluster = new FileCluster();
        await cluster.StartAsync("locks");

        await using (var writer = cluster.FileSystem.FileStream.New(cluster.GetPath("locks", "a"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            writer.WriteByte(1);
            await writer.FlushAsync(TestContext.Current.CancellationToken);
            cluster.Write("locks", "b");
            (await cluster.WaitForRunsAsync(nameof(FileCrumbs.WithLocks), 1)).ShouldBe(["b"]);
            writer.WriteByte(2);
        }

        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.WithLocks), 2)).ShouldBe(["b", "a"]);
    }
}
