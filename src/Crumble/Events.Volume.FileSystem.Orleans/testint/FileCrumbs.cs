using System.Collections.Concurrent;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>The crumbs of the tests, for each test a volume of its own. They keep their runs here: the silos run in this process.</summary>
public class FileCrumbs(IVolumeClient volume)
{
    private static readonly ConcurrentQueue<(string Crumb, string Path)> Runs = new();

    public static IEnumerable<string> RunsOf(string crumb) => Runs.Where(run => run.Crumb == crumb).Select(static run => run.Path);

    [Crumb]
    [VolumeEvent(VolumeKey = "arrivals", PathFilter = "**/*.txt")]
    public void New(string path) => Runs.Enqueue((nameof(New), path));

    [Crumb(IsSingleAndSynchronized = true)]
    [VolumeEvent(VolumeKey = "arrivals", PathFilter = "**/*.txt")]
    public void NewOrChanged(string path) => Runs.Enqueue((nameof(NewOrChanged), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "silos")]
    public void OnSilos(string path) => Runs.Enqueue((nameof(OnSilos), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "rights")]
    public void WithRights(string path) => Runs.Enqueue((nameof(WithRights), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "locks")]
    public void WithLocks(string path) => Runs.Enqueue((nameof(WithLocks), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "late")]
    public void Late(string path) => Runs.Enqueue((nameof(Late), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "times")]
    public void WithTimes(string path) => Runs.Enqueue((nameof(WithTimes), path));

    /// <summary>It reads the file that has started it, and writes one that starts the next crumb.</summary>
    [Crumb]
    [VolumeEvent(VolumeKey = "scans", PathFilter = "in/**")]
    public async Task Scan(string path)
    {
        await using var content = await volume.GetContent(path) ?? throw new InvalidOperationException($"There is no '{path}'.");
        using var reader = new StreamReader(content);
        await volume.WriteModel(path.Replace("in/", "out/", StringComparison.Ordinal) + ".json", new ScanResult(path, await reader.ReadToEndAsync()));
    }

    [Crumb]
    [VolumeEvent(VolumeKey = "scans", PathFilter = "out/**/*.json")]
    public async Task Archive(string path)
    {
        var result = await volume.GetModel<ScanResult>(path);
        Runs.Enqueue((nameof(Archive), $"{path}: {result?.Path} {result?.Text}"));
    }

    public sealed record ScanResult(string Path, string Text);
}
