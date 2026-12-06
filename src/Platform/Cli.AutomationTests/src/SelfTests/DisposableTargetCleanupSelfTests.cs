using _42.Platform.Cli.AutomationTests.Running;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// What the cleanup of a disposable project or organization does after each run of sform (DisposableTargetCleanup),
// without a target: done when the delete or purge worked or the target is gone, a purge when the case left the target
// deleted or purged an organization (whose purge took the Owner's membership, so the delete's preview answers 403), the
// maintenance purge for a stale sign-in, and a failure for anything else.
[Category(CliCategories.SelfTest)]
public sealed class DisposableTargetCleanupSelfTests
{
    private const string Project = "acme.cli-20261206-101500-ab12-prj-x1";
    private const string Organization = "cli-20261206-101500-ab12-org-y2";

    [Test]
    public async Task Delete_ThatWorkedOrFoundNothing_IsDone()
    {
        await Assert.That(DisposableTargetCleanup.AfterDelete(Run(0, $"Deleted the project '{Project}'."), Project)).IsEqualTo(CleanupStep.Done);
        await Assert.That(DisposableTargetCleanup.AfterDelete(Run(2, $"The project '{Project}' doesn't exist.\n  Error code: NotFound"), Project)).IsEqualTo(CleanupStep.Done);
    }

    [Test]
    public async Task Delete_OfATargetTheCaseLeftDeleted_IsPurged()
    {
        var project = Run(2, $"The project '{Project}' was deleted on 2026-12-06 10:20:00Z; it is restorable until 2026-12-20 10:20:00Z.\n  Error code: ProjectDeleted");
        var organization = Run(2, $"The organization '{Organization}' was deleted on 2026-12-06 10:20:00Z; it is restorable until 2026-12-20 10:20:00Z.\n  Error code: OrganizationDeleted");

        await Assert.That(DisposableTargetCleanup.AfterDelete(project, Project)).IsEqualTo(CleanupStep.Purge);
        await Assert.That(DisposableTargetCleanup.AfterDelete(organization, Organization)).IsEqualTo(CleanupStep.Purge);
    }

    // ACC-DEL-05 purges its organization: the purge removed the Owner's membership, so the preview of the cleanup's delete
    // answers 403; account points purge then reads the deletion and ends with 42.
    [Test]
    public async Task Delete_OfAnOrganizationThePurgeTookTheOwnerOf_IsPurged()
    {
        var refused = Run(44, $"No Owner access to '{Organization}'.\n  Error code: AccessDenied");

        await Assert.That(DisposableTargetCleanup.AfterDelete(refused, Organization)).IsEqualTo(CleanupStep.Purge);
        await Assert.That(DisposableTargetCleanup.AfterPurge(Run(42, $"The organization '{Organization}' is purged already."))).IsEqualTo(CleanupStep.Done);
    }

    [Test]
    public async Task StaleSignIn_IsLeftToTheMaintenancePurge()
    {
        var stale = Run(44, "Your sign-in is too old for this change.\n  Error code: StepUpRequired");

        await Assert.That(DisposableTargetCleanup.AfterDelete(stale, Project)).IsEqualTo(CleanupStep.LeaveToMaintenance);
        await Assert.That(DisposableTargetCleanup.AfterPurge(stale)).IsEqualTo(CleanupStep.LeaveToMaintenance);
        await Assert.That(DisposableTargetCleanup.IsStepUpRequired(Run(2, "  Error code: StepUpRequired"))).IsFalse();
    }

    [Test]
    public async Task AnyOtherRefusal_Fails()
    {
        await Assert.That(DisposableTargetCleanup.AfterDelete(Run(2, "The deployment shows it as its exhibition.\n  Error code: ExhibitionInUse"), Project)).IsEqualTo(CleanupStep.Fail);
        await Assert.That(DisposableTargetCleanup.AfterDelete(Run(3, "The service failed."), Organization)).IsEqualTo(CleanupStep.Fail);

        // the code of the other kind is not the case's deletion of this target
        await Assert.That(DisposableTargetCleanup.AfterDelete(Run(2, "  Error code: OrganizationDeleted"), Project)).IsEqualTo(CleanupStep.Fail);
        await Assert.That(DisposableTargetCleanup.AfterPurge(Run(44, $"No Owner access to '{Organization}'.\n  Error code: AccessDenied"))).IsEqualTo(CleanupStep.Fail);
    }

    [Test]
    public async Task Purge_ThatWasAskedForOrDone_IsDone()
    {
        await Assert.That(DisposableTargetCleanup.AfterPurge(Run(0, $"The purge of the project '{Project}' starts within a few minutes."))).IsEqualTo(CleanupStep.Done);
        await Assert.That(DisposableTargetCleanup.AfterPurge(Run(42, $"The project '{Project}' is purged already."))).IsEqualTo(CleanupStep.Done);
        await Assert.That(DisposableTargetCleanup.AfterPurge(Run(2, $"The project '{Project}' doesn't exist."))).IsEqualTo(CleanupStep.Done);
    }

    private static SformResult Run(int exitCode, string stdout)
    {
        return new SformResult(["account", "points"], "sform account points", exitCode, stdout + "\n", string.Empty, [], TimeSpan.Zero, false, ".", ".");
    }
}
