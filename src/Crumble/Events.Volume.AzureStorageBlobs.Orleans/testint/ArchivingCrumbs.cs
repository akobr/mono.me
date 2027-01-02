namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>Crumbs that bring the files of a folder into Azure. Their application has a volume in each store.</summary>
public class ArchivingCrumbs(IVolumeClient volume, IVolumeClient<ArchivingCrumbs.Archive> archive)
{
    /// <summary>The volume of its file is the one of the chain, and the other one has a name.</summary>
    [Crumb]
    [VolumeEvent(VolumeKey = "inbox", PathFilter = "*.txt")]
    public async Task Send(string path)
    {
        await using var content = await volume.GetContent(path) ?? throw new InvalidOperationException($"There is no '{path}'.");
        await archive.WriteContent(path, content);
    }

    [Crumb]
    [VolumeEvent(VolumeKey = "archive")]
    public async Task Receive(string path)
    {
        await using var content = await volume.GetContent(path) ?? throw new InvalidOperationException($"There is no '{path}'.");
        using var reader = new StreamReader(content);
        VolumeCrumbs.Runs.Enqueue((nameof(Receive), $"{path}: {await reader.ReadToEndAsync()}"));
    }

    public sealed class Archive : IVolumeContext
    {
        public string VolumeKey => "archive";

        public string RootPath => "sent";
    }
}
