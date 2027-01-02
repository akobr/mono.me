using _42.Crumble.Volume.FileSystem.IntegrationTests;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.IntegrationTests;

/// <summary>Folders that the silos cannot read for a while.</summary>
public class FolderRightsTests
{
    [Fact]
    public async Task A_folder_without_rights_keeps_its_files_and_its_old_ones_stay_old()
    {
        await using var cluster = new FileCluster();
        Assert.SkipUnless(FolderRights.AreChecked(cluster.Temporary), "The rights of a folder do not hold for this user.");
        cluster.Write("rights", "first/old");
        cluster.Write("rights", "second/old");
        cluster.FileSystem.CreateFolderLink(cluster.GetPath("rights", "link"), cluster.Temporary.Outside);
        cluster.FileSystem.File.WriteAllText(cluster.FileSystem.Path.Join(cluster.Temporary.Outside, "secret"), "outside");

        using (FolderRights.Deny(cluster.Temporary, cluster.GetPath("rights", "first")))
        {
            await cluster.StartAsync("rights");
            cluster.Find("rights")!.Unlisted.ShouldBe(["first/"]);
        }

        await cluster.WaitForAsync(() => cluster.Find("rights")!.Unlisted is { Length: 0 });
        cluster.Write("rights", "first/new");
        await cluster.WaitForRunsAsync(nameof(FileCrumbs.WithRights), 1);

        using (FolderRights.Deny(cluster.Temporary, cluster.GetPath("rights", "second")))
        {
            cluster.Write("rights", "first/newer");
            await cluster.WaitForRunsAsync(nameof(FileCrumbs.WithRights), 2);
        }

        (await cluster.WaitForRunsAsync(nameof(FileCrumbs.WithRights), 2)).ShouldBe(["first/new", "first/newer"]);
    }
}
