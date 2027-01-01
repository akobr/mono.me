using System.Collections.Concurrent;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ.IntegrationTests;

/// <summary>The crumbs that an application has started. Each test has one, also when its application starts again.</summary>
public sealed class VolumeLog
{
    private readonly ConcurrentQueue<VolumeStart> _starts = new();

    public IEnumerable<VolumeStart> Starts => _starts;

    public IEnumerable<string> Paths => _starts.Select(static start => start.Path);

    public void Add(VolumeStart start) => _starts.Enqueue(start);
}
