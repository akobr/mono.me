using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>Silos that stop and start, and what they leave to each other.</summary>
public class SiloTests
{
    [Fact]
    public async Task A_file_starts_its_crumb_once_whatever_the_silos_do()
    {
        await using var cluster = new FileCluster();
        cluster.Write("silos", "old");
        await cluster.StartAsync("silos");
        string[] first = [.. Enumerable.Range(0, 25).Select(static number => $"in/{number % 3}/{number:00}")];
        Array.ForEach(first, path => cluster.Write("silos", path));
        await cluster.WaitForAsync(() => FileCrumbs.RunsOf(nameof(FileCrumbs.OnSilos)).Any());

        // one of them has the polling, which goes on at the other one
        await cluster.Silos.StartAdditionalSiloAsync();
        await cluster.Silos.StopSiloAsync(cluster.Silos.Silos[0]);
        await cluster.Silos.StopSiloAsync(cluster.Silos.Silos[0]);
        cluster.Write("silos", "after the first silos");
        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.OnSilos), 26)).ShouldBe([.. first, "after the first silos"], ignoreOrder: true);

        await cluster.StopAsync();
        cluster.Write("silos", "between");
        await cluster.StartAsync("silos");
        cluster.Write("silos", "after");

        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.OnSilos), 28)).ShouldBe([.. first, "after the first silos", "between", "after"], ignoreOrder: true);
    }
}
