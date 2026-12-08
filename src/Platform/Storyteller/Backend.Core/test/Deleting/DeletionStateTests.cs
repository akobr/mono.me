using _42.Platform.Storyteller.Deleting;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// "Deleted" has one definition: the organization's stamp, else the project's, else the view's tombstone (ancestor
// first).
public class DeletionStateTests
{
    private static readonly DateTimeOffset DeletedAt = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void None_FindsNothingAndIsActive()
    {
        var state = DeletionState.None;

        state.Find().ShouldBeNull();
        state.Find("staging").ShouldBeNull();
        state.IsDeleted("staging").ShouldBeFalse();
        state.OrganizationExists.ShouldBeTrue();
        state.ProjectExists.ShouldBeTrue();
        Should.NotThrow(() => state.EnsureActive("staging"));
    }

    [Fact]
    public void Find_ADeletedOrganization_WinsOverTheProjectAndTheView()
    {
        var organization = Notice(DeletionTargetKind.Organization, "org");
        var state = new DeletionState(organization, Notice(DeletionTargetKind.Project, "project"), Views(("staging", Notice(DeletionTargetKind.View, "view"))));

        state.Find().ShouldBeSameAs(organization);
        state.Find("staging").ShouldBeSameAs(organization);
        state.Find("other").ShouldBeSameAs(organization);
    }

    [Fact]
    public void Find_ADeletedProject_WinsOverItsViews()
    {
        var project = Notice(DeletionTargetKind.Project, "project");
        var state = new DeletionState(null, project, Views(("staging", Notice(DeletionTargetKind.View, "view"))));

        state.Find().ShouldBeSameAs(project);
        state.Find("staging").ShouldBeSameAs(project);
    }

    [Fact]
    public void Find_ADeletedView_OnlyForThatView()
    {
        var view = Notice(DeletionTargetKind.View, "view");
        var state = new DeletionState(null, null, Views(("staging", view)));

        state.Find().ShouldBeNull();
        state.Find("staging").ShouldBeSameAs(view);
        state.Find("default").ShouldBeNull();
        state.Find("Staging").ShouldBeNull("view names are compared as they are");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnsureActive_UnderADeletedOrganization_ThrowsItsNotice(bool asConflict)
    {
        var organization = Notice(DeletionTargetKind.Organization, "org");
        var state = new DeletionState(organization, null, Views(("staging", Notice(DeletionTargetKind.View, "view"))));

        var exception = Should.Throw<TargetDeletedException>(() => state.EnsureActive("staging", asConflict));

        exception.Notice.ShouldBeSameAs(organization);
        exception.ErrorCode.ShouldBe(ErrorCodes.OrganizationDeleted);
        exception.AsConflict.ShouldBe(asConflict);
        exception.IncludesActor.ShouldBeTrue();
    }

    [Fact]
    public void EnsureActive_ADeletedView_ThrowsViewDeleted()
    {
        var state = new DeletionState(null, null, Views(("staging", Notice(DeletionTargetKind.View, "view"))));

        Should.Throw<TargetDeletedException>(() => state.EnsureActive("staging")).ErrorCode.ShouldBe(ErrorCodes.ViewDeleted);
        Should.NotThrow(() => state.EnsureActive());
        Should.NotThrow(() => state.EnsureActive("default"));
    }

    [Fact]
    public void TargetDeletedException_NamesTheTargetAndTheRestoreWindow()
    {
        var project = Notice(DeletionTargetKind.Project, "project");

        var exception = new TargetDeletedException(project);

        exception.ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted);
        exception.Message.ShouldBe("The project 'acme.web' was deleted on 2026-12-06 10:00:00Z; it is restorable until 2026-12-20 10:00:00Z.");
        new TargetDeletedException(Notice(DeletionTargetKind.Organization, "org")).Message.ShouldStartWith("The organization 'acme' was deleted on ");
        new TargetDeletedException(Notice(DeletionTargetKind.View, "view")).Message.ShouldStartWith("The view 'staging' of the project 'acme.web' was deleted on ");
    }

    [Fact]
    public void TargetDeletedException_WithoutActor_KeepsTheNoticeAndTheStatus()
    {
        var exception = new TargetDeletedException(Notice(DeletionTargetKind.View, "view"), asConflict: true);

        var forMachine = exception.WithoutActor();

        forMachine.IncludesActor.ShouldBeFalse();
        forMachine.AsConflict.ShouldBeTrue();
        forMachine.Notice.ShouldBeSameAs(exception.Notice);
        forMachine.Message.ShouldBe(exception.Message);
        forMachine.ErrorCode.ShouldBe(ErrorCodes.ViewDeleted);
        forMachine.WithoutActor().ShouldBeSameAs(forMachine);
    }

    [Fact]
    public void AcceptsBufferedWrite_OnlyForAnActiveTargetThatExistedWhenTheWriteWasRecorded()
    {
        var recordedAt = DeletedAt;
        var active = new DeletionState(null, null, Views(("staging", Notice(DeletionTargetKind.View, "view"))))
        {
            OrganizationCreatedAt = recordedAt.AddDays(-10),
            ProjectCreatedAt = recordedAt.AddDays(-1),
        };

        DeletionState.None.AcceptsBufferedWrite("staging", recordedAt).ShouldBeTrue("a point without CreatedAt predates the record");
        active.AcceptsBufferedWrite(null, recordedAt).ShouldBeTrue();
        active.AcceptsBufferedWrite("default", recordedAt).ShouldBeTrue();
        active.AcceptsBufferedWrite("staging", recordedAt).ShouldBeFalse("the view is deleted");
        active.AcceptsBufferedWrite(null, recordedAt.AddDays(-2)).ShouldBeFalse("the project was created after the write: an earlier project of its name");
        (active with { ProjectCreatedAt = null, OrganizationCreatedAt = recordedAt.AddSeconds(1) }).AcceptsBufferedWrite(null, recordedAt).ShouldBeFalse("the organization is newer");
        (active with { ProjectExists = false }).AcceptsBufferedWrite(null, recordedAt).ShouldBeFalse("the project's point is gone");
        new DeletionState(null, Notice(DeletionTargetKind.Project, "project"), Views()).AcceptsBufferedWrite(null, recordedAt).ShouldBeFalse();
        new DeletionState(Notice(DeletionTargetKind.Organization, "org"), null, Views()).AcceptsBufferedWrite(null, recordedAt).ShouldBeFalse();
    }

    [Fact]
    public async Task DeletionStateReaderNone_AnswersNothingDeleted()
    {
        var reader = DeletionStateReader.None;

        (await reader.GetStateAsync("acme", "web", allowCached: false, TestContext.Current.CancellationToken)).ShouldBeSameAs(DeletionState.None);
        (await reader.GetDeletedKeysAsync(["acme", "acme.web"], TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    private static Dictionary<string, DeletionNotice> Views(params (string Name, DeletionNotice Notice)[] views)
    {
        return views.ToDictionary(view => view.Name, view => view.Notice, StringComparer.Ordinal);
    }

    private static DeletionNotice Notice(DeletionTargetKind kind, string deletionId) => new()
    {
        Kind = kind,
        Organization = "acme",
        Project = kind == DeletionTargetKind.Organization ? null : "web",
        View = kind == DeletionTargetKind.View ? "staging" : null,
        DeletionId = deletionId,
        DeletedAt = DeletedAt,
        DeletedBy = AuditActor.Account("ada", "Ada"),
        PurgeAfter = DeletedAt.AddDays(14),
    };
}
