using Orleans;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>
/// A crumb that reads the blob that started it, and passes the path on to one that runs under another context key and reads
/// it too. They keep what they read in <see cref="VolumeCrumbs.Runs"/>.
/// </summary>
public class ReadingCrumbs(IVolumeClient volume, IGrainFactory grains)
{
    [Crumb]
    [VolumeAction(VolumeKey = "scans")]
    public async Task Read(string path)
    {
        await ReadAsync(nameof(Read), path);
        await new ReadingCrumbsExecutor(grains, CrumbExecutionContextProvider.FromContextKey("tenant-a")).ReadForTenant(path);
    }

    [Crumb]
    public Task ReadForTenant(string path) => ReadAsync(nameof(ReadForTenant), path);

    private async Task ReadAsync(string crumb, string path)
    {
        await using var content = await volume.GetContent(path) ?? throw new InvalidOperationException($"There is no '{path}'.");
        using var reader = new StreamReader(content);
        VolumeCrumbs.Runs.Enqueue((crumb, $"{path}: {await reader.ReadToEndAsync()}"));
    }
}
