using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The lifecycle of an organization and a project (spec 2026-12-06, sections 4 and 5): the delete, the restore and the
// purge request, each one batch of core "access" with the stamp, the job and the access audit record.
public class AccessPointDeletionTests(Startup startup)
    : DeletionTestsBase(startup)
{
    [Fact]
    public async Task DeleteProject_WritesTheStampTheJobAndTheRecordInOneBatch()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var service = CreateService(storage);

        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId, "Owner"), TestContext.Current.CancellationToken);

        var batch = storage.CoreInterceptor.Batches.Should().ContainSingle().Which;
        batch.StatusCode.Should().Be(HttpStatusCode.OK);
        batch.Operations.Select(operation => (operation.Kind, operation.Id)).Should().Equal(
            (BatchOperationKind.Replace, $"apt.{projectKey}"),
            (BatchOperationKind.Create, $"del.{deletion.DeletionId}"),
            (BatchOperationKind.Create, batch.Operations[2].Id));
        batch.Operations[0].IfMatchEtag.Should().NotBeNullOrEmpty("the stamp replaces the point read for the role decision");
        batch.Operations[2].Id.Should().StartWith("aca.");

        deletion.Should().BeEquivalentTo(new
        {
            Key = projectKey,
            Kind = DeletionTargetKind.Project,
            Status = DeletionStatus.Pending,
            DeletedAt = Clock.Now,
            PurgeAfter = Clock.Now.AddDays(14),
            CanRestore = true,
        });
        deletion.DeletedBy.Id.Should().Be(ownerId);
        deletion.DeletionId.Should().MatchRegex("^[0-9a-f]{32}$");

        var point = await ReadPointAsync(projectKey);
        point.Deletion.Should().BeEquivalentTo(new { deletion.DeletionId, DeletedAt = Clock.Now, PurgeAfter = Clock.Now.AddDays(14), PurgedAt = (DateTimeOffset?)null });
        point.AccessMap.Should().ContainKey(ownerId, "the members stay until the purge");

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Should().BeEquivalentTo(new
        {
            Kind = DeletionTargetKind.Project,
            Key = projectKey,
            Status = DeletionStatus.Pending,
            Stage = DeletionStage.Machines,
            PurgeAfter = Clock.Now.AddDays(14),
            NextAttemptAt = Clock.Now.AddDays(14),
            TargetCreatedAt = point.CreatedAt,
            TargetInstance = point.Instance,
            TimeToLiveInSeconds = (int?)null,
        });

        var record = (await ReadRecordsAsync(projectKey)).Last();
        record.Action.Should().Be(AccessAuditAction.AccessPointDeleted);
        record.Id.Should().Be(batch.Operations[2].Id);
        record.Actor.Id.Should().Be(ownerId);
        record.NewValue.Should().Contain(deletion.DeletionId);
    }

    [Fact]
    public async Task Delete_WithoutRetention_WaitsTheSettlingTimeBeforeThePurge()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var service = CreateService(options: new DeletionOptions { RetentionDays = 0 });

        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.PurgeAfter.Should().Be(Clock.Now);
        deletion.CanRestore.Should().BeFalse("the window is closed, though the job stays restorable until it is claimed");
        (await ReadJobAsync(deletion.DeletionId)).NextAttemptAt.Should().Be(Clock.Now + DeletionTiming.SettlingTime);
    }

    [Fact]
    public async Task Delete_Repeated_ReturnsTheSameDeletionAndRecordsNothing()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var service = CreateService();
        var first = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var records = await ReadRecordsAsync(projectKey);

        Clock.Advance(TimeSpan.FromMinutes(5));
        var second = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        second.DeletionId.Should().Be(first.DeletionId);
        second.DeletedAt.Should().Be(first.DeletedAt);
        (await ReadRecordsAsync(projectKey)).Should().HaveCount(records.Count);
    }

    [Fact]
    public async Task DeleteProject_ByTheOrganizationOwner_GuardsTheOrganizationPointInTheBatch()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var projectOwnerId = await CreateBareAccountAsync();
        var projectKey = await CreateProjectAsync(organization, ownerId);

        // the organization's Owner leaves the project to another Owner: the organization's role still manages it
        await GrantAsync(ownerId, projectOwnerId, projectKey, AccountRole.Owner);
        await Access.RemoveMemberAsync(projectKey, ownerId, AccessCaller.Account(ownerId));
        var storage = new InterceptedRepositoryProvider(Repositories);

        var deletion = await CreateService(storage).DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.Status.Should().Be(DeletionStatus.Pending);
        var operations = storage.CoreInterceptor.Batches.Should().ContainSingle().Which.Operations;
        operations.Select(operation => (operation.Kind, operation.Id)).Take(3).Should().Equal(
            (BatchOperationKind.Replace, $"apt.{projectKey}"),
            (BatchOperationKind.Replace, $"apt.{organization}"),
            (BatchOperationKind.Create, $"del.{deletion.DeletionId}"));
        operations[1].IfMatchEtag.Should().NotBeNullOrEmpty();
        (await ReadPointAsync(organization)).Deletion.Should().BeNull("the organization's point is only a guard");
    }

    [Fact]
    public async Task DeleteProject_ByAnAdministrator_IsRefusedAndWritesNothing()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var administratorId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, administratorId, projectKey, AccountRole.Administrator);
        var storage = new InterceptedRepositoryProvider(Repositories);

        var delete = () => CreateService(storage).DeleteAccessPointAsync(projectKey, AccessCaller.Account(administratorId), TestContext.Current.CancellationToken);

        await delete.Should().ThrowAsync<AccessDeniedException>();
        storage.CoreInterceptor.Batches.Should().BeEmpty();
        (await ReadPointAsync(projectKey)).Deletion.Should().BeNull();
    }

    [Fact]
    public async Task DeleteProject_TheAccountMapAloneGrantsNothing()
    {
        // the account claims Owner, the point's map (the authority for changes) says Reader
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var memberId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, memberId, projectKey, AccountRole.Reader);
        var account = await Core.ReadItemAsync<AccountEntity>(memberId, new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition));
        account.Resource.AccessMap[projectKey] = AccountRole.Owner;
        await Core.ReplaceItemAsync(account.Resource, memberId, new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition));

        var delete = () => CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(memberId), TestContext.Current.CancellationToken);

        await delete.Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task DeleteProject_AnOwnerDemotedBeforeTheBatch_IsRefusedOnTheNextAttempt()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var secondOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, secondOwnerId, projectKey, AccountRole.Owner);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var batches = 0;
        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (++batches == 1)
            {
                await Access.SetMemberRoleAsync(projectKey, secondOwnerId, AccountRole.Administrator, AccessCaller.Account(ownerId));
            }

            return null;
        };

        var delete = () => CreateService(storage).DeleteAccessPointAsync(projectKey, AccessCaller.Account(secondOwnerId), TestContext.Current.CancellationToken);

        await delete.Should().ThrowAsync<AccessDeniedException>();
        storage.CoreInterceptor.Batches.Select(batch => batch.StatusCode).Should().Equal(HttpStatusCode.PreconditionFailed);
        (await ReadPointAsync(projectKey)).Deletion.Should().BeNull();
    }

    [Fact]
    public async Task Delete_MissingTarget_IsNotFound()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();

        var delete = () => CreateService().DeleteAccessPointAsync($"{organization}.missing", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await delete.Should().ThrowAsync<NotFoundException>()).Which.ErrorCode.Should().Be(ErrorCodes.NotFound);
    }

    [Fact]
    public async Task Delete_AProtectedTarget_IsExhibitionInUse()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var service = CreateService(protection: new TestProtection(projectKey, organization));

        var deleteProject = () => service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var deleteOrganization = () => service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await deleteProject.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.ExhibitionInUse);
        (await deleteOrganization.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.ExhibitionInUse);
        (await ReadPointAsync(projectKey)).Deletion.Should().BeNull();
    }

    [Fact]
    public async Task RestoreProject_RemovesTheStampAndKeepsTheJobAsAReceipt()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var storage = new InterceptedRepositoryProvider(Repositories);
        Clock.Advance(TimeSpan.FromDays(15));

        // past PurgeAfter, but not claimed: nothing was removed, so it is restorable (decision 17)
        var restored = await CreateService(storage).RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        restored.Key.Should().Be(projectKey);
        restored.Deletion.Should().BeNull();
        storage.CoreInterceptor.Batches.Should().ContainSingle().Which.Operations.Select(operation => (operation.Kind, operation.Id)).Take(2).Should().Equal(
            (BatchOperationKind.Replace, $"apt.{projectKey}"),
            (BatchOperationKind.Replace, $"del.{deletion.DeletionId}"));
        (await ReadPointAsync(projectKey)).Deletion.Should().BeNull();
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Restored);
        job.RestoredAt.Should().Be(Clock.Now);
        job.RestoredBy!.Id.Should().Be(ownerId);
        job.TimeToLiveInSeconds.Should().Be(DeletionTiming.ReceiptTimeToLiveSeconds);
        (await ReadRecordsAsync(projectKey)).Select(record => record.Action).TakeLast(2).Should().Equal(
            AccessAuditAction.AccessPointDeleted,
            AccessAuditAction.AccessPointRestored);
    }

    [Fact]
    public async Task Restore_AnActiveTarget_ReturnsItAndRecordsNothing()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var records = await ReadRecordsAsync(projectKey);
        var storage = new InterceptedRepositoryProvider(Repositories);

        var point = await CreateService(storage).RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        point.Key.Should().Be(projectKey);
        storage.CoreInterceptor.Batches.Should().BeEmpty();
        (await ReadRecordsAsync(projectKey)).Should().HaveCount(records.Count);
    }

    // An Owner of the organization restores a project without a role in it, but reading its point (members, the machine
    // authentication policy, the description, the settings) needs Administrator of the project: they get the key and the
    // deletion only, of an active project and of a restored one. The project's own Owner gets the point.
    [Fact]
    public async Task RestoreProject_ByAnOrganizationOwnerWithoutARoleInIt_ReturnsOnlyTheKeyAndTheDeletion()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var projectOwnerId = await CreateBareAccountAsync();
        var projectKey = await CreateProjectAsync(organization, ownerId);
        await GrantAsync(ownerId, projectOwnerId, projectKey, AccountRole.Owner);
        await Access.RemoveMemberAsync(projectKey, ownerId, AccessCaller.Account(ownerId));
        var stored = await ReadPointAsync(projectKey);
        await ReplacePointAsync(stored with
        {
            Description = "Payroll",
            MachineAuthentication = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey },
        });
        var service = CreateService();

        var active = await service.RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var restored = await service.RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var ofProjectOwner = await service.RestoreAccessPointAsync(projectKey, AccessCaller.Account(projectOwnerId), TestContext.Current.CancellationToken);

        foreach (var point in new[] { active, restored })
        {
            point.Key.Should().Be(projectKey);
            point.Deletion.Should().BeNull();
            point.AccessMap.Should().BeEmpty();
            point.MachineAuthentication.Should().BeNull();
            point.Description.Should().BeNull();
            point.Settings.Should().BeNull();
        }

        (await ReadPointAsync(projectKey)).AccessMap.Should().ContainKey(projectOwnerId, "only the answer is reduced");
        ofProjectOwner.AccessMap.Should().ContainKey(projectOwnerId);
        ofProjectOwner.MachineAuthentication!.CredentialKind.Should().Be(MachineCredentialKind.ApiKey);
        ofProjectOwner.Description.Should().Be("Payroll");
    }

    [Theory]
    [InlineData(DeletionStatus.Purging)]
    [InlineData(DeletionStatus.Failed)]
    public async Task Restore_AfterThePurgeClaimedTheJob_IsDeletionInProgress(DeletionStatus status)
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var job = await ReadJobAsync(deletion.DeletionId);
        await ReplaceJobAsync(job with { Status = status, LeaseUntil = Clock.Now.AddMinutes(5) });

        var restore = () => service.RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await restore.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.DeletionInProgress);
        (await ReadPointAsync(projectKey)).Deletion.Should().NotBeNull();
    }

    [Fact]
    public async Task Restore_LosingTheRaceToAClaim_IsDeletionInProgress()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var deletion = await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var batches = 0;
        storage.CoreInterceptor.BeforeBatch = async batch =>
        {
            // the worker claims the job between the restore's read and its batch
            if (++batches == 1 && batch.Contains(BatchOperationKind.Replace, $"del.{deletion.DeletionId}"))
            {
                var job = await ReadJobAsync(deletion.DeletionId);
                await ReplaceJobAsync(job with { Status = DeletionStatus.Purging, LeaseUntil = Clock.Now.AddMinutes(5) });
            }

            return null;
        };

        var restore = () => CreateService(storage).RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await restore.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.DeletionInProgress);
        storage.CoreInterceptor.Batches.Select(batch => batch.StatusCode).Should().Equal(HttpStatusCode.PreconditionFailed);
        (await ReadPointAsync(projectKey)).Deletion.Should().NotBeNull("the failed batch restored nothing");
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Purging);
    }

    [Fact]
    public async Task RequestPurge_SetsTheRequestAndTheEarliestAttempt_AndIsIdempotent()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        Clock.Advance(TimeSpan.FromMinutes(1));

        var requested = await service.RequestAccessPointPurgeAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        Clock.Advance(TimeSpan.FromMinutes(1));
        var repeated = await service.RequestAccessPointPurgeAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        requested.PurgeRequestedAt.Should().Be(deletion.DeletedAt.AddMinutes(1));
        requested.PurgeRequestedBy!.Id.Should().Be(ownerId);
        requested.PurgeAfter.Should().Be(deletion.PurgeAfter, "the restore window of the point is not changed");
        repeated.PurgeRequestedAt.Should().Be(requested.PurgeRequestedAt);
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Pending);
        job.NextAttemptAt.Should().Be(deletion.DeletedAt + DeletionTiming.SettlingTime, "no purge starts before the settling time");
        (await ReadPointAsync(projectKey)).Deletion!.PurgeAfter.Should().Be(deletion.PurgeAfter);
    }

    [Fact]
    public async Task RequestPurge_OfAnActiveTarget_IsTargetNotDeleted()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();

        var purge = () => CreateService().RequestAccessPointPurgeAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await purge.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.TargetNotDeleted);
    }

    [Fact]
    public async Task RequestPurge_OfAClaimedJob_ReturnsItAsItIs()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var job = await ReadJobAsync(deletion.DeletionId);
        await ReplaceJobAsync(job with { Status = DeletionStatus.Purging });

        var purge = await service.RequestAccessPointPurgeAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        purge.Status.Should().Be(DeletionStatus.Purging);
        purge.PurgeRequestedAt.Should().BeNull();
        purge.CanRestore.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteOrganization_ListsEveryProject_AndItsProjectsInheritTheStamp()
    {
        var (ownerId, organization, baseKey) = await CreateOrganizationAsync();
        var otherOwnerId = await CreateBareAccountAsync();
        var secondKey = await CreateProjectAsync(organization, ownerId);

        // a project the organization's Owner is not a member of
        await GrantAsync(ownerId, otherOwnerId, secondKey, AccountRole.Owner);
        await Access.RemoveMemberAsync(secondKey, ownerId, AccessCaller.Account(ownerId));
        var storage = new InterceptedRepositoryProvider(Repositories);
        var service = CreateService(storage);

        var deletion = await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.Kind.Should().Be(DeletionTargetKind.Organization);
        deletion.Projects.Should().BeEquivalentTo(new[] { baseKey, secondKey });
        storage.CoreInterceptor.Batches.Should().ContainSingle().Which.Operations.Select(operation => operation.Id).Take(2).Should().Equal(
            $"apt.{organization}",
            $"del.{deletion.DeletionId}");
        (await ReadPointAsync(baseKey)).Deletion.Should().BeNull("only the organization is stamped");
        (await ReadRecordsAsync(organization)).Last().Action.Should().Be(AccessAuditAction.AccessPointDeleted);

        // ancestor first: the project's Owner learns that the organization is deleted, a stranger does not
        var strangerId = await CreateBareAccountAsync();
        var byProjectOwner = () => service.DeleteAccessPointAsync(secondKey, AccessCaller.Account(otherOwnerId), TestContext.Current.CancellationToken);
        var byStranger = () => service.DeleteAccessPointAsync(secondKey, AccessCaller.Account(strangerId), TestContext.Current.CancellationToken);
        var restoreProject = () => service.RestoreAccessPointAsync(baseKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var deleted = (await byProjectOwner.Should().ThrowAsync<TargetDeletedException>()).Which;
        deleted.ErrorCode.Should().Be(ErrorCodes.OrganizationDeleted);
        deleted.Notice.DeletionId.Should().Be(deletion.DeletionId);
        deleted.AsConflict.Should().BeFalse();
        await byStranger.Should().ThrowAsync<AccessDeniedException>();
        (await restoreProject.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.OrganizationDeleted);
    }

    [Fact]
    public async Task RestoreOrganization_LeavesAProjectDeletedBeforeAlone()
    {
        var (ownerId, organization, baseKey) = await CreateOrganizationAsync();
        var otherKey = await CreateProjectAsync(organization, ownerId);
        var service = CreateService();
        var projectDeletion = await service.DeleteAccessPointAsync(baseKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        Clock.Advance(TimeSpan.FromDays(1));
        var organizationDeletion = await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var restored = await service.RestoreAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        restored.Deletion.Should().BeNull();
        (await ReadJobAsync(organizationDeletion.DeletionId)).Status.Should().Be(DeletionStatus.Restored);
        var project = await ReadPointAsync(baseKey);
        project.Deletion!.DeletionId.Should().Be(projectDeletion.DeletionId, "a project deleted on its own keeps its own stamp and window");
        project.Deletion.PurgeAfter.Should().Be(projectDeletion.PurgeAfter);
        (await ReadJobAsync(projectDeletion.DeletionId)).Status.Should().Be(DeletionStatus.Pending);
        (await ReadPointAsync(otherKey)).Deletion.Should().BeNull();
    }

    [Fact]
    public async Task DeleteOrganization_ByAProjectOwner_IsRefused()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var projectOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, projectOwnerId, projectKey, AccountRole.Owner);

        var delete = () => CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(projectOwnerId), TestContext.Current.CancellationToken);

        await delete.Should().ThrowAsync<AccessDeniedException>();
    }
}
