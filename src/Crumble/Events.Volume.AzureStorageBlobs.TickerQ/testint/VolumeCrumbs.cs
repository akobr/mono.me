namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

/// <summary>The crumbs of the tests, as they would be on Orleans.</summary>
public class VolumeCrumbs(VolumeLog log, IVolumeClient volume, ICrumbExecutionContextProvider context)
{
    [Crumb]
    [VolumeEvent(VolumeKey = "files")]
    public void Stored(string path)
    {
        var running = context.GetExecutionContext();
        log.Add(new VolumeStart(path, running.ContextKey, running.Properties.AsReadOnly()));
    }

    /// <summary>It has two events for the same blobs, and opens each blob in the volume of the event.</summary>
    [Crumb]
    [VolumeEvent(VolumeKey = "scans", PathFilter = "in/**/*.txt")]
    [VolumeEvent(VolumeKey = "scans", PathFilter = "in/2027/*")]
    public async Task Scanned(string path)
    {
        await using var content = await volume.GetContent(path) ?? throw new InvalidOperationException($"There is no '{path}'.");
        using var reader = new StreamReader(content);
        var running = context.GetExecutionContext();
        log.Add(new VolumeStart(path, running.ContextKey, running.Properties.AsReadOnly(), await reader.ReadToEndAsync()));
    }
}
