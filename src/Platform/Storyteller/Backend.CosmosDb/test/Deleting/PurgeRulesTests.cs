#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The checks before a claim (spec 2026-12-06, section 7, step 2) and the ends of a run: a job whose target was restored
// is a Restored receipt, one whose ancestor was purged is Purged with it, a protected target waits Pending and stays
// restorable; a machine whose provider is not configured fails the job; the end of a slice and a cancellation save the
// job for the next run without a failure.
public class PurgeRulesTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task TargetRestoredBehindTheJob_ClosesTheJobAsRestored()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedAsync(organization, "base.rst.crm", "default.rst.crm", ("ViewName", "default"));
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        var point = await ReadPointAsync(projectKey);
        await ReplacePointAsync(point with { Deletion = null });
        PassTheWindow();

        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Restored);
        job.TimeToLiveInSeconds.Should().BeGreaterThan(0);
        (await ReadPointAsync(projectKey)).Deletion.Should().BeNull();
        (await ListItemsAsync(organization)).Should().Contain(item => item.Id == "default.rst.crm");
    }

    [Fact]
    public async Task TargetDeletedAgain_ClosesTheOlderJobAsRestored()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        var point = await ReadPointAsync(projectKey);
        await ReplacePointAsync(point with { Deletion = point.Deletion! with { DeletionId = Guid.NewGuid().ToString("N") } });
        PassTheWindow();

        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);

        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Restored);
        (await ReadPointAsync(projectKey)).Deletion.Should().NotBeNull("the newer deletion stays");
    }

    [Fact]
    public async Task AncestorPurged_ClosesTheJobsOfItsProjectsAndViewsAsPurged()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        await Views.CreateViewAsync(organization, "web", new ViewCreate { Name = Staging }, AuditActor.Account(ownerId));
        var deletions = CreateDeletions();
        var project = await deletions.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        var view = await deletions.DeleteViewAsync(organization, "web", Staging, AccessCaller.Account(ownerId), Cancellation);

        // the organization's point as an ancestor's purge leaves it; the project of the view as a purge leaves it
        var organizationPurge = Guid.NewGuid().ToString("N");
        var organizationPoint = await ReadPointAsync(organization);
        await ReplacePointAsync(organizationPoint with { Deletion = Stamp(organizationPurge) with { PurgedAt = Time.Now } });
        PassTheWindow();

        await RunAsync(CreateWorker(), [project.DeletionId, view.DeletionId]);

        var projectJob = await ReadJobAsync(project.DeletionId);
        projectJob.Status.Should().Be(DeletionStatus.Purged);
        projectJob.SupersededBy.Should().Be(organizationPurge);
        var viewJob = await ReadJobAsync(view.DeletionId);
        viewJob.Status.Should().Be(DeletionStatus.Purged);
        viewJob.SupersededBy.Should().Be(organizationPurge);
        (await ReadPointAsync(webKey)).DeletedViews.Should().ContainKey(Staging, "a superseded job writes nothing but itself");
    }

    [Fact]
    public async Task ViewOfAPurgedProject_IsClosedAsPurgedByTheProjectsPurge()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await Views.CreateViewAsync(organization, "base", new ViewCreate { Name = Staging }, AuditActor.Account(ownerId));
        var view = await CreateDeletions().DeleteViewAsync(organization, "base", Staging, AccessCaller.Account(ownerId), Cancellation);
        var projectPurge = Guid.NewGuid().ToString("N");
        var point = await ReadPointAsync(projectKey);
        await ReplacePointAsync(new AccessPointEntity
        {
            Key = point.Key,
            AccessMap = new(),
            Deletion = Stamp(projectPurge) with { PurgedAt = Time.Now },
            TimeToLiveInSeconds = DeletionTiming.NameReleaseSeconds,
        });
        PassTheWindow();

        await RunAsync(CreateWorker(), [view.DeletionId]);

        var job = await ReadJobAsync(view.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.SupersededBy.Should().Be(projectPurge);
    }

    [Fact]
    public async Task ProtectedTarget_StaysPendingForADay_AndRestorable()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedAsync(organization, "base.rst.crm", "default.rst.crm", ("ViewName", "default"));
        var deletions = CreateDeletions();
        var deletion = await deletions.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();

        (await RunAsync(CreateWorker(protection: new TestProtection(projectKey)), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Pending);
        job.LastError.Should().Be("The exhibition uses this target.");
        job.NextAttemptAt.Should().Be(Time.Now.AddDays(1));
        job.StartedAt.Should().BeNull();
        (await ListItemsAsync(organization)).Should().Contain(item => item.Id == "default.rst.crm");

        // nothing started, so the target is restored as any Pending deletion
        await deletions.RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Restored);
        (await ReadPointAsync(projectKey)).Deletion.Should().BeNull();
    }

    // While the deployment does not know yet what it protects, the job is looked at again soon, and then purged.
    [Fact]
    public async Task TargetProtectedForNow_IsPurgedOnceItIsNot()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var undecided = new TestProtection(projectKey) { RetryDelay = DeletionTiming.UndecidedProtectionRetry };

        (await RunAsync(CreateWorker(protection: undecided), [deletion.DeletionId])).Should().Be(1);

        var held = await ReadJobAsync(deletion.DeletionId);
        held.Status.Should().Be(DeletionStatus.Pending);
        held.NextAttemptAt.Should().Be(Time.Now.AddMinutes(5));

        Time.Advance(DeletionTiming.UndecidedProtectionRetry);
        await RunAsync(CreateWorker(), [deletion.DeletionId]);

        var purged = await ReadJobAsync(deletion.DeletionId);
        purged.Status.Should().Be(DeletionStatus.Purged, purged.LastError);
    }

    [Fact]
    public async Task ClientCredentialsWithoutTheirProvider_FailTheJob_UntilTheProviderIsConfigured()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();

        await RunAsync(CreateWorker(machines: new MachineRouter(null)), [deletion.DeletionId]);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Failed);
        job.Stage.Should().Be(DeletionStage.Machines);
        job.Attempts.Should().Be(1);
        job.LastError.Should().Contain("not configured");
        job.NextAttemptAt.Should().Be(Time.Now.AddMinutes(1));
        (await ListItemsAsync(organization)).Count(item => item.PartitionKey == "base.access" && !item.IsAccessAudit && !item.Id.Contains('.')).Should().BeGreaterThan(0);

        // a restore is refused once the purge has started
        var restore = () => CreateDeletions().RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        (await restore.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.DeletionInProgress);

        Time.Advance(TimeSpan.FromMinutes(1));
        await RunAsync(CreateWorker(), [deletion.DeletionId]);

        job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Machines.Should().Be(2);
        IdentityProvider.Calls.Where(call => call.StartsWith("delete:", StringComparison.Ordinal)).Should().ContainSingle();
    }

    // The Owners of the target read LastError: what a service answers names the deployment's resources and identities, so
    // the job keeps the stage and the status only.
    [Fact]
    public async Task RefusalOfAService_IsKeptAsItsStageAndStatus_WithoutItsText()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletions = CreateDeletions();
        var deletion = await deletions.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        Eraser.Failure = new Azure.RequestFailedException(
            403,
            "Caller is not authorized. Caller: oid=0b7c;iss=https://sts.windows.net/72f9/ Resource: '/subscriptions/5f1e/resourcegroups/prod/providers/microsoft.keyvault/vaults/prod-kv'");

        await RunAsync(CreateWorker(), [deletion.DeletionId]);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Failed);
        job.Stage.Should().Be(DeletionStage.Keys);
        job.LastError.Should().Be("Deleting the encryption keys failed (HTTP 403).");
        var read = await deletions.GetAccessPointDeletionAsync(projectKey, deletionId: null, ownerId, Cancellation);
        read!.Progress!.LastError.Should().Be(job.LastError);

        Eraser.Failure = null;
        Time.Advance(TimeSpan.FromMinutes(1));
        await RunAsync(CreateWorker(), [deletion.DeletionId]);
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Purged);
    }

    // The accounts of a page are changed one by one: the slice ends between two of them, not after the page, and the next
    // run reads the page again and counts every account once.
    [Fact]
    public async Task EndOfTheSlice_AmongTheAccounts_PausesTheJobBeforeTheNextAccount()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var accounts = new HashSet<string>(StringComparer.Ordinal) { ownerId };

        for (var index = 0; index < 3; index++)
        {
            var memberId = await CreateBareAccountAsync();
            await GrantAsync(ownerId, memberId, projectKey, AccountRole.Reader);
            accounts.Add(memberId);
        }

        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var moved = 0;
        storage.CoreInterceptor.AfterBatch = batch =>
        {
            if (accounts.Any(accountId => batch.Contains(BatchOperationKind.Replace, accountId)) && Interlocked.Exchange(ref moved, 1) == 0)
            {
                Time.Advance(TimeSpan.FromMinutes(5));
            }

            return Task.CompletedTask;
        };

        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var paused = await ReadJobAsync(deletion.DeletionId);
        paused.Status.Should().Be(DeletionStatus.Purging);
        paused.Stage.Should().Be(DeletionStage.Accounts);
        paused.Report.Accounts.Should().Be(1);

        Time.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Accounts.Should().Be(4);
    }

    [Fact]
    public async Task EndOfTheSlice_PausesTheJobForTheNextRun_WithoutAFailure()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var moved = 0;
        storage.Interceptor.AfterBatch = batch =>
        {
            // the first batch of data takes longer than the slice
            if (IsDataDelete(batch) && Interlocked.Exchange(ref moved, 1) == 0)
            {
                Time.Advance(TimeSpan.FromMinutes(5));
            }

            return Task.CompletedTask;
        };

        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var paused = await ReadJobAsync(deletion.DeletionId);
        paused.Status.Should().Be(DeletionStatus.Purging);
        paused.Stage.Should().Be(DeletionStage.Data);
        paused.LeaseUntil.Should().Be(Time.Now);
        paused.NextAttemptAt.Should().Be(Time.Now);
        paused.Attempts.Should().Be(0);
        paused.Report.Machines.Should().Be(2);

        // the next minute's run takes it over at once and finishes it, counting every item once
        Time.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Attempts.Should().Be(0);
        job.Report.Items.Should().BeEquivalentTo(SeededProjectItems());
    }

    [Fact]
    public async Task Cancellation_SavesTheJobForTheRunAfterAMinute()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        storage.Interceptor.AfterBatch = batch =>
        {
            if (IsDataDelete(batch))
            {
                cancellation.Cancel();
            }

            return Task.CompletedTask;
        };

        var run = () => RunAsync(CreateWorker(storage), [deletion.DeletionId], cancellationToken: cancellation.Token);
        await run.Should().ThrowAsync<OperationCanceledException>();

        var saved = await ReadJobAsync(deletion.DeletionId);
        saved.Status.Should().Be(DeletionStatus.Purging);
        saved.LeaseUntil.Should().Be(Time.Now.AddMinutes(1));
        saved.NextAttemptAt.Should().Be(Time.Now.AddMinutes(1));
        saved.Attempts.Should().Be(0);

        // within the minute nothing takes it; after it, the next run finishes it
        storage.Interceptor.Reset();
        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(0);
        Time.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Items.Should().BeEquivalentTo(SeededProjectItems());
    }

    private AccessPointDeletionEntity Stamp(string deletionId) => new()
    {
        DeletionId = deletionId,
        DeletedAt = Time.Now,
        DeletedBy = AuditActor.System,
        PurgeAfter = Time.Now,
    };
}
