using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization;
using Orleans.Storage;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>The state outside of this process. The tests of the clusters keep theirs in memory.</summary>
public class StateTests
{
    /// <summary>The storages of Orleans write them as JSON, and a silo that stops gives them to another one.</summary>
    [Fact]
    public async Task The_state_goes_through_the_serializers_of_orleans()
    {
        await using var cluster = new FileCluster();
        await cluster.StartAsync("silos", silos: 1);
        var services = cluster.Silos.Silos[0].ServiceProvider;
        var files = new KnownFiles();
        files.Set("in/ä/", KnownFiles.GetName("a"), KnownFiles.GetStamp(DateTime.UnixEpoch, 5));
        var state = new FileVolumeEventPoolingState(["in/"], ["in/b/"], files.ToBlock(), WasEmpty: true, UnreadSinceEmpty: ["in/c/"]);

        var json = new JsonGrainStorageSerializer(services.GetRequiredService<OrleansJsonSerializer>());
        ShouldBeTheSame(json.Deserialize<FileVolumeEventPoolingState>(json.Serialize(state)));
        ShouldBeTheSame(services.GetRequiredService<Serializer>().Deserialize<FileVolumeEventPoolingState>(services.GetRequiredService<Serializer>().SerializeToArray(state)));

        void ShouldBeTheSame(FileVolumeEventPoolingState? copy)
        {
            copy.ShouldNotBeNull().Parts.ShouldBe(state.Parts);
            copy.Unlisted.ShouldBe(state.Unlisted);
            copy.Files.ShouldBe(state.Files);
            copy.WasEmpty.ShouldBeTrue();
            copy.UnreadSinceEmpty.ShouldBe(state.UnreadSinceEmpty);
        }
    }
}
