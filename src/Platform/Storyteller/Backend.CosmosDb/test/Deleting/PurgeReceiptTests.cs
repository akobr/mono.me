#nullable enable

using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The receipt of a purge for an Owner who neither deleted the target nor asked for its purge (their request came second
// and found it asked already): the Accounts stage removes the target from their account before Sweep and Finalize, but
// the access points keep their Owners until Finalize stubs them in the batch that makes the job Purged, so they read the
// deletion until then and a 404 (sform's --wait) is the end of the purge.
public class PurgeReceiptTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task OtherOwnerOfAnOrganization_ReadsItsDeletionUntilFinalize()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var otherOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, otherOwnerId, organization, AccountRole.Owner);
        var deletions = CreateDeletions();
        var deletion = await deletions.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), Cancellation);
        await deletions.RequestAccessPointPurgeAsync(organization, AccessCaller.Account(ownerId), Cancellation);
        var second = await deletions.RequestAccessPointPurgeAsync(organization, AccessCaller.Account(otherOwnerId), Cancellation);
        second.PurgeRequestedBy!.Id.Should().Be(ownerId, "the second request finds the purge asked already");

        var (beforeFinalize, accountBeforeFinalize) = await PurgeReadingBeforeFinalizeAsync(deletions, organization, deletion.DeletionId, otherOwnerId);

        accountBeforeFinalize!.AccessMap.Should().NotContainKey(organization, "the Accounts stage ran before Finalize");
        beforeFinalize.Should().NotBeNull("the organization's point names them its Owner until Finalize");
        beforeFinalize!.Status.Should().Be(DeletionStatus.Purging);
        beforeFinalize.Progress.Should().NotBeNull();
        beforeFinalize.CanRestore.Should().BeFalse();

        // the stub grants nothing: the deletion is gone for them only with the end of the purge
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Purged);
        (await deletions.GetAccessPointDeletionAsync(organization, deletion.DeletionId, otherOwnerId, Cancellation)).Should().BeNull();
        (await deletions.GetAccessPointDeletionAsync(organization, deletion.DeletionId, ownerId, Cancellation))!.Status.Should().Be(DeletionStatus.Purged);
    }

    [Fact]
    public async Task OwnerOfAProjectOnly_ReadsItsDeletionUntilFinalize_AndTheOrganizationsOwnersTheReceipt()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var otherOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, otherOwnerId, organization, AccountRole.Owner);
        var projectKey = await CreateProjectAsync(organization, ownerId);
        var projectOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, projectOwnerId, projectKey, AccountRole.Owner);
        var deletions = CreateDeletions();
        var deletion = await deletions.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        await deletions.RequestAccessPointPurgeAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        await deletions.RequestAccessPointPurgeAsync(projectKey, AccessCaller.Account(projectOwnerId), Cancellation);

        var (beforeFinalize, accountBeforeFinalize) = await PurgeReadingBeforeFinalizeAsync(deletions, projectKey, deletion.DeletionId, projectOwnerId);

        accountBeforeFinalize!.AccessMap.Should().NotContainKey(projectKey, "the Accounts stage ran before Finalize");
        beforeFinalize.Should().NotBeNull("the project's point names them its Owner until Finalize");
        beforeFinalize!.Status.Should().Be(DeletionStatus.Purging);
        beforeFinalize.Progress.Should().NotBeNull();

        (await deletions.GetAccessPointDeletionAsync(projectKey, deletion.DeletionId, projectOwnerId, Cancellation)).Should().BeNull();
        var ofOtherOwner = await deletions.GetAccessPointDeletionAsync(projectKey, deletion.DeletionId, otherOwnerId, Cancellation);
        ofOtherOwner.Should().NotBeNull("an Owner of the organization reads the receipt of its project's purge");
        ofOtherOwner!.Status.Should().Be(DeletionStatus.Purged);
        ofOtherOwner.Report.Should().NotBeNull();
    }

    // Lets the window pass and runs the purge; right before its final batch (the stub of the point and the Purged job), the
    // reader reads the deletion and their account as they are then.
    private async Task<(AccessPointDeletion? Deletion, AccountEntity? Account)> PurgeReadingBeforeFinalizeAsync(
        CosmosDeletionService deletions,
        string key,
        string deletionId,
        string readerId)
    {
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var pointId = $"{AccessPointEntity.IdPrefix}{key}";
        var jobId = DeletionEntity.GetId(deletionId);
        AccessPointDeletion? deletion = null;
        AccountEntity? account = null;
        storage.CoreInterceptor.BeforeBatch = async batch =>
        {
            if (batch.Contains(BatchOperationKind.Replace, pointId) && batch.Contains(BatchOperationKind.Replace, jobId))
            {
                account = await ReadAccountAsync(readerId);
                deletion = await deletions.GetAccessPointDeletionAsync(key, deletionId, readerId, Cancellation);
            }

            return null;
        };

        (await RunAsync(CreateWorker(storage), [deletionId])).Should().Be(1);
        storage.CoreInterceptor.Batches.Should().Contain(batch => batch.Contains(BatchOperationKind.Replace, pointId) && batch.Contains(BatchOperationKind.Replace, jobId));
        return (deletion, account);
    }
}
