using System.Collections.Concurrent;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>
/// The crumbs of the tests, for each test a volume of its own. They keep their runs in <see cref="Runs"/>: the silos run
/// in this process.
/// </summary>
public class VolumeCrumbs
{
    public static readonly ConcurrentQueue<(string Crumb, string Path)> Runs = new();

    [Crumb]
    [VolumeEvent(VolumeKey = "files")]
    public void All(string path) => Runs.Enqueue((nameof(All), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "files", PathFilter = "in/**/*.txt")]
    [VolumeEvent(VolumeKey = "files", PathFilter = "**/a.*")]
    public void Texts(string path) => Runs.Enqueue((nameof(Texts), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "pages", PathFilter = "in/*")]
    [VolumeEvent(VolumeKey = "pages", PathFilter = "out/*")]
    public void Many(string path) => Runs.Enqueue((nameof(Many), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "changes")]
    public void New(string path) => Runs.Enqueue((nameof(New), path));

    [Crumb(IsSingleAndSynchronized = true)]
    [VolumeEvent(VolumeKey = "changes")]
    public void NewOrChanged(string path) => Runs.Enqueue((nameof(NewOrChanged), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "late")]
    public void Late(string path) => Runs.Enqueue((nameof(Late), path));

    [Crumb]
    [VolumeEvent(VolumeKey = "stopping")]
    public void Interrupted(string path) => Runs.Enqueue((nameof(Interrupted), path));
}
