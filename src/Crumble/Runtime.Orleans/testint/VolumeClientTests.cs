using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Which volume and folder the volume clients of a crumb have.</summary>
public class VolumeClientTests(CrumbClusterFixture fixture) : IClassFixture<CrumbClusterFixture>
{
    [Fact]
    public async Task A_crumb_works_in_the_volume_of_its_chain_and_in_the_folder_of_its_context_key()
    {
        var keys = Enumerable.Range(0, 8).Select(static index => $"tenant-{index}").ToArray();

        var places = await Task.WhenAll(keys.Select(key =>
            new VolumeCrumbsExecutor(fixture.Cluster.Client, CrumbExecutionContextProvider.FromContextKey(key)).Enter($"volume-{key}")));

        places.ShouldBe(keys.Select(static key => new[]
        {
            "default:",
            $"default:tenants/{key}",
            $"volume-{key}:",
            $"volume-{key}:tenants/{key}",
        }));
    }
}
