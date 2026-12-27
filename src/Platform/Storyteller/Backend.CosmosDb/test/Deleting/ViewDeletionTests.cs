using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The lifecycle of a view: its tombstone on its project's access point, its job and its record in one batch of core
// "access"; a registered view and an implicit one (found only in the data).
public class ViewDeletionTests(Startup startup)
    : DeletionTestsBase(startup)
{
    private IViewService Views => Context.Services.GetRequiredService<IViewService>();

    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    [Fact]
    public async Task DeleteRegisteredView_WritesTheTombstoneTheJobAndTheRecordInOneBatch()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "rollout" }, AuditActor.Account(ownerId));
        var storage = new InterceptedRepositoryProvider(Repositories);

        var deletion = await CreateService(storage).DeleteViewAsync(organization, "base", "rollout", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.Should().BeEquivalentTo(new
        {
            Organization = organization,
            Project = "base",
            View = "rollout",
            WasRegistered = true,
            Status = DeletionStatus.Pending,
            PurgeAfter = Clock.Now.AddDays(14),
            CanRestore = true,
        });
        var batch = storage.CoreInterceptor.Batches.Should().ContainSingle().Which;
        batch.Operations.Select(operation => (operation.Kind, operation.Id)).Take(2).Should().Equal(
            (BatchOperationKind.Replace, $"apt.{projectKey}"),
            (BatchOperationKind.Create, $"del.{deletion.DeletionId}"));
        batch.Operations.Should().HaveCount(3);
        batch.Operations[2].Id.Should().StartWith("aca.");

        var point = await ReadPointAsync(projectKey);
        point.Deletion.Should().BeNull();
        point.DeletedViews.Should().ContainKey("rollout").WhoseValue.Should().BeEquivalentTo(new { deletion.DeletionId, WasRegistered = true });
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Should().BeEquivalentTo(new { Kind = DeletionTargetKind.View, Key = projectKey, View = "rollout", TargetInstance = point.Instance, TargetCreatedAt = point.CreatedAt });

        var record = (await ReadRecordsAsync(projectKey)).Last();
        record.Action.Should().Be(AccessAuditAction.ViewDeleted);
        record.PartitionKey.Should().Be("access");
        record.Target.Should().BeEquivalentTo(new { Kind = AccessAuditTargetKind.View, Id = "rollout" });

        // the registration stays until the purge
        (await Views.GetViewsAsync(organization, "base", discover: false, includeDeleted: true)).Select(view => view.Name).Should().Contain("rollout");
    }

    [Fact]
    public async Task DeleteImplicitView_RemembersItWasNotRegistered()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await CreateResponsibilityAsync(organization, "base", "hidden");

        var deletion = await CreateService().DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.WasRegistered.Should().BeFalse();
        (await ReadPointAsync(projectKey)).DeletedViews!["hidden"].WasRegistered.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteView_Repeated_ReturnsTheSameDeletion()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        var first = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var records = await ReadRecordsAsync(projectKey);

        var second = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        second.DeletionId.Should().Be(first.DeletionId);
        (await ReadRecordsAsync(projectKey)).Should().HaveCount(records.Count);
    }

    [Fact]
    public async Task DeleteView_Refusals()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var contributorId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, contributorId, projectKey, AccountRole.Contributor);
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();

        var missing = () => service.DeleteViewAsync(organization, "base", "missing", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var defaultView = () => service.DeleteViewAsync(organization, "base", Constants.DefaultViewName, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var byContributor = () => service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(contributorId), TestContext.Current.CancellationToken);
        var otherProject = () => service.DeleteViewAsync(organization, "missing", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await missing.Should().ThrowAsync<NotFoundException>()).Which.ErrorCode.Should().Be(ErrorCodes.NotFound);
        (await defaultView.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.DefaultViewProtected);
        await byContributor.Should().ThrowAsync<AccessDeniedException>();
        await otherProject.Should().ThrowAsync<NotFoundException>();
        (await ReadPointAsync(projectKey)).DeletedViews.Should().BeNull();
    }

    [Fact]
    public async Task DeleteView_OfADeletedProject_IsProjectDeleted()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var delete = () => service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await delete.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.ProjectDeleted);
    }

    [Fact]
    public async Task RestoreView_RemovesTheTombstone_AndReturnsTheRegisteredView()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = "rollout", Description = "Canary" }, AuditActor.Account(ownerId));
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        var deletion = await service.DeleteViewAsync(organization, "base", "rollout", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var storage = new InterceptedRepositoryProvider(Repositories);

        var view = await CreateService(storage).RestoreViewAsync(organization, "base", "rollout", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        view.Should().BeEquivalentTo(new { Name = "rollout", Description = "Canary", IsRegistered = true, Deletion = (DeletionNotice)null });
        storage.CoreInterceptor.Batches.Should().ContainSingle().Which.StatusCode.Should().Be(HttpStatusCode.OK);
        var point = await ReadPointAsync(projectKey);
        point.DeletedViews.Should().ContainSingle().Which.Key.Should().Be("hidden", "another view's deletion stays");
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Restored);
        (await ReadRecordsAsync(projectKey)).Last().Action.Should().Be(AccessAuditAction.ViewRestored);

        var implicitView = await service.RestoreViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        implicitView.Should().BeEquivalentTo(new { Name = "hidden", IsRegistered = false });
        (await ReadPointAsync(projectKey)).DeletedViews.Should().BeNull("the last tombstone leaves no empty map");
    }

    [Fact]
    public async Task RestoreView_AfterTheClaim_IsDeletionInProgress()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        var deletion = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var job = await ReadJobAsync(deletion.DeletionId);
        await ReplaceJobAsync(job with { Status = DeletionStatus.Purging });

        var restore = () => service.RestoreViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await restore.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.DeletionInProgress);
    }

    [Fact]
    public async Task RequestViewPurge_SetsTheRequest_AndAnActiveViewIsTargetNotDeleted()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await CreateResponsibilityAsync(organization, "base", "hidden");
        await CreateResponsibilityAsync(organization, "base", "kept");
        var service = CreateService();
        var deletion = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        Clock.Advance(TimeSpan.FromMinutes(10));

        var requested = await service.RequestViewPurgeAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var active = () => service.RequestViewPurgeAsync(organization, "base", "kept", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        requested.PurgeRequestedAt.Should().Be(Clock.Now);
        (await ReadJobAsync(deletion.DeletionId)).NextAttemptAt.Should().Be(Clock.Now);
        (await active.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.TargetNotDeleted);
    }

    [Fact]
    public async Task GetViewDeletion_ReadsTheLatestJobOfTheView()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        var deletion = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var latest = await service.GetViewDeletionAsync(organization, "base", "hidden", null, TestContext.Current.CancellationToken);
        var byId = await service.GetViewDeletionAsync(organization, "base", "hidden", deletion.DeletionId, TestContext.Current.CancellationToken);
        var ofAnotherView = await service.GetViewDeletionAsync(organization, "base", "other", deletion.DeletionId, TestContext.Current.CancellationToken);

        latest!.DeletionId.Should().Be(deletion.DeletionId);
        latest.CanRestore.Should().BeTrue();
        byId!.DeletionId.Should().Be(deletion.DeletionId);
        ofAnotherView.Should().BeNull();
    }

    // The API refuses v1/acme.app/x/views/v by its name (424-241). A caller of the service that hands these names over means
    // the legacy project "acme.app.x": the job and the tombstone address that project ("acme" with "app.x"), whose data and
    // point the purge then finds, never an organization "acme.app" that does not exist.
    [Fact]
    public async Task DeleteView_OfADottedOrganization_AddressesTheLegacyProjectOfItsKey()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var projectKey = $"{organization}.app.x";
        await Core.UpsertItemAsync(
            new AccessPointEntity { Key = projectKey, AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
        await CreateResponsibilityAsync(organization, "app.x", "staging");
        var service = CreateService();

        var deletion = await service.DeleteViewAsync($"{organization}.app", "x", "staging", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.Should().BeEquivalentTo(new { Organization = organization, Project = "app.x", View = "staging" });
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Should().BeEquivalentTo(new { Organization = organization, Project = "app.x", Key = projectKey, View = "staging" });
        (await ReadPointAsync(projectKey)).DeletedViews.Should().ContainKey("staging");
        (await service.GetViewDeletionAsync(organization, "app.x", "staging", null, TestContext.Current.CancellationToken))!.DeletionId.Should().Be(deletion.DeletionId);
        (await service.GetViewDeletionAsync($"{organization}.app", "x", "staging", null, TestContext.Current.CancellationToken))!.DeletionId.Should().Be(deletion.DeletionId);

        var view = await service.RestoreViewAsync($"{organization}.app", "x", "staging", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        view.Name.Should().Be("staging");
        (await ReadPointAsync(projectKey)).DeletedViews.Should().BeNull();
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Restored);
    }

    private Task CreateResponsibilityAsync(string organization, string project, string view)
    {
        return Annotations.CreateAnnotationAsync(organization, new Responsibility
        {
            AnnotationKey = AnnotationKey.CreateResponsibility("billing"),
            AnnotationType = AnnotationType.Responsibility,
            Name = "billing",
            ProjectName = project,
            ViewName = view,
        });
    }
}
