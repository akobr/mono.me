using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>The sweep is for each host, so nothing of one host may come with it.</summary>
public class HostNeutralityTests
{
    [Fact]
    public void No_assembly_of_a_host_comes_with_the_events()
    {
        var assemblies = Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(static path => Path.GetFileName(path)!).ToList();

        assemblies.ShouldContain("42.Crumble.Events.Volume.AzureStorageBlobs.dll");
        assemblies.ShouldNotContain(static name => name.Contains("Orleans", StringComparison.OrdinalIgnoreCase) || name.Contains("TickerQ", StringComparison.OrdinalIgnoreCase));
    }
}
