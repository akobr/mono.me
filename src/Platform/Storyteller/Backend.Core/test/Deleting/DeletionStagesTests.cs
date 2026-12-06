using _42.Platform.Storyteller.Deleting;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// The order of a purge per kind: access first, the access point last; a view has no access, keys, invitations or accounts
// of its own.
public class DeletionStagesTests
{
    [Theory]
    [InlineData(DeletionTargetKind.Organization)]
    [InlineData(DeletionTargetKind.Project)]
    public void For_AnAccessPoint_RemovesAccessFirstAndThePointLast(DeletionTargetKind kind)
    {
        DeletionStages.For(kind).ShouldBe(
        [
            DeletionStage.Machines,
            DeletionStage.Credentials,
            DeletionStage.Data,
            DeletionStage.Keys,
            DeletionStage.Archives,
            DeletionStage.Invitations,
            DeletionStage.Accounts,
            DeletionStage.Sweep,
            DeletionStage.Finalize,
        ]);
    }

    [Fact]
    public void For_AView_RemovesItsDataAndArchives()
    {
        DeletionStages.For(DeletionTargetKind.View).ShouldBe(
            [DeletionStage.Data, DeletionStage.Archives, DeletionStage.Sweep, DeletionStage.Finalize]);
    }

    [Theory]
    [InlineData(DeletionTargetKind.Organization)]
    [InlineData(DeletionTargetKind.Project)]
    [InlineData(DeletionTargetKind.View)]
    public void Next_WalksEveryStageOfTheKindOnceAndEndsWithDone(DeletionTargetKind kind)
    {
        var walked = new List<DeletionStage>();

        for (var stage = DeletionStages.Resume(kind, DeletionStage.Machines); stage != DeletionStage.Done; stage = DeletionStages.Next(kind, stage))
        {
            walked.Add(stage);
        }

        walked.ShouldBe(DeletionStages.For(kind));
        DeletionStages.Next(kind, DeletionStage.Finalize).ShouldBe(DeletionStage.Done);
    }

    [Theory]
    [InlineData(DeletionStage.Machines, DeletionStage.Data)]
    [InlineData(DeletionStage.Credentials, DeletionStage.Data)]
    [InlineData(DeletionStage.Data, DeletionStage.Data)]
    [InlineData(DeletionStage.Keys, DeletionStage.Archives)]
    [InlineData(DeletionStage.Invitations, DeletionStage.Sweep)]
    [InlineData(DeletionStage.Accounts, DeletionStage.Sweep)]
    [InlineData(DeletionStage.Finalize, DeletionStage.Finalize)]
    [InlineData(DeletionStage.Done, DeletionStage.Done)]
    public void Resume_AViewAtAStageItSkips_RunsTheNextOfItsOwn(DeletionStage stored, DeletionStage resumed)
    {
        DeletionStages.Resume(DeletionTargetKind.View, stored).ShouldBe(resumed);
    }

    [Theory]
    [InlineData(DeletionStage.Machines)]
    [InlineData(DeletionStage.Accounts)]
    [InlineData(DeletionStage.Done)]
    public void Resume_AnAccessPoint_RunsItsStoredStage(DeletionStage stored)
    {
        DeletionStages.Resume(DeletionTargetKind.Project, stored).ShouldBe(stored);
    }
}
