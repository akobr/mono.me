#nullable enable

using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// A purge that is throttled, fails or crashes resumes from its checkpoint without skipping anything or counting anything
// twice (spec 2026-12-06, section 7, steps 3 and 4), and the pacer keeps it within its budget of request units.
public class PurgeResumeTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task ThrottledBatch_WaitsAsAskedAndIsRepeated_WithinTheRun()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var throttled = 0;
        storage.Interceptor.BeforeBatch = batch =>
        {
            if (IsDataDelete(batch) && Interlocked.Increment(ref throttled) <= 3)
            {
                batch.RetryAfter = TimeSpan.FromSeconds(2);
                return Task.FromResult<HttpStatusCode?>(HttpStatusCode.TooManyRequests);
            }

            return Task.FromResult<HttpStatusCode?>(null);
        };

        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Attempts.Should().Be(0);
        job.Report.Items.Should().BeEquivalentTo(SeededProjectItems());
        Time.Waits.Count(wait => wait == TimeSpan.FromSeconds(2)).Should().Be(3);
    }

    [Fact]
    public async Task ThrottledTooOften_FailsTheJob_AndTheNextAttemptResumesWithoutSkippingOrCountingTwice()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        storage.Interceptor.BeforeBatch = batch =>
        {
            // the second batch of data and every repetition of it
            if (IsDataDelete(batch) && storage.Interceptor.Batches.Count(IsDataDelete) >= 1)
            {
                batch.RetryAfter = TimeSpan.FromMilliseconds(5);
                return Task.FromResult<HttpStatusCode?>(HttpStatusCode.TooManyRequests);
            }

            return Task.FromResult<HttpStatusCode?>(null);
        };

        await RunAsync(CreateWorker(storage), [deletion.DeletionId]);

        var failed = await ReadJobAsync(deletion.DeletionId);
        failed.Status.Should().Be(DeletionStatus.Failed);
        failed.Stage.Should().Be(DeletionStage.Data);
        failed.Attempts.Should().Be(1);
        failed.LastError.Should().Be("Deleting the data failed (HTTP 429).");
        failed.NextAttemptAt.Should().Be(Time.Now.AddMinutes(1));
        failed.LeaseUntil.Should().BeNull();
        failed.Report.Machines.Should().Be(2);
        failed.Report.Credentials.Should().Be(3);
        failed.Report.Items.Values.Sum().Should().BeInRange(1, 19, "one batch of data went before the throttling");
        storage.Interceptor.Batches.Count(batch => batch.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(11);

        // before its time the job waits; then it resumes at its stage and counts every item once
        storage.Interceptor.Reset();
        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(0);
        Time.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync(CreateWorker(storage), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Attempts.Should().Be(0);
        job.Report.Machines.Should().Be(2);
        job.Report.Credentials.Should().Be(3);
        job.Report.Items.Should().BeEquivalentTo(SeededProjectItems());
        storage.Interceptor.Batches.Should().NotContain(batch => IsAccessPartition(batch) && batch.Operations.Any(operation => operation.Kind == BatchOperationKind.Delete), "the access was removed before the failure");
    }

    [Fact]
    public async Task CrashBetweenAMachineDeleteAndItsSave_IsAFailedAttempt_AndResumesWithoutSkippingOrCountingTwice()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var machines = new MachineRouter(IdentityProvider);
        var jobId = DeletionEntity.GetId(deletion.DeletionId);

        // after the first machine is deleted, no save of the job gets through: the run dies as a process would
        storage.CoreInterceptor.BeforeBatch = batch => Task.FromResult<HttpStatusCode?>(
            machines.Deletes >= 1 && batch.Contains(BatchOperationKind.Replace, jobId) ? HttpStatusCode.ServiceUnavailable : null);

        (await RunAsync(CreateWorker(storage, machines), [deletion.DeletionId])).Should().Be(0);

        var crashed = await ReadJobAsync(deletion.DeletionId);
        crashed.Status.Should().Be(DeletionStatus.Purging);
        crashed.Stage.Should().Be(DeletionStage.Machines);
        crashed.Report.Machines.Should().Be(0);
        crashed.Cursor.Should().Contain("Machine");
        crashed.LeaseUntil.Should().Be(Time.Now.AddMinutes(5));
        machines.Deletes.Should().Be(1);

        // the lease runs out: the next run counts a failed attempt and backs off
        storage.CoreInterceptor.Reset();
        Time.Advance(TimeSpan.FromMinutes(6));
        (await RunAsync(CreateWorker(storage, machines), [deletion.DeletionId])).Should().Be(1);

        var abandoned = await ReadJobAsync(deletion.DeletionId);
        abandoned.Status.Should().Be(DeletionStatus.Failed);
        abandoned.Attempts.Should().Be(1);
        abandoned.LastError.Should().Be("The previous run did not finish.");
        abandoned.NextAttemptAt.Should().Be(Time.Now.AddMinutes(1));
        abandoned.Cursor.Should().Be(crashed.Cursor);

        Time.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync(CreateWorker(storage, machines), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Machines.Should().Be(2);
        job.Report.Credentials.Should().Be(3);
        job.Report.Items.Should().BeEquivalentTo(SeededProjectItems());
        machines.Deletes.Should().Be(2, "each machine's credential is deleted once");
        IdentityProvider.Calls.Count(call => call.StartsWith("delete:", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task Pacer_WaitsForEveryMachineDeleteAndThrottledBatch()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await SeedProjectAsync(organization, "base", ownerId);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var throttled = 0;
        storage.Interceptor.BeforeBatch = batch =>
        {
            if (IsDataDelete(batch) && Interlocked.Increment(ref throttled) == 1)
            {
                batch.RetryAfter = TimeSpan.FromSeconds(3);
                return Task.FromResult<HttpStatusCode?>(HttpStatusCode.TooManyRequests);
            }

            return Task.FromResult<HttpStatusCode?>(null);
        };

        // at 100 RU/s a machine delete (estimated at 20 RU) waits 200 ms
        (await RunAsync(CreateWorker(storage, budget: 100), [deletion.DeletionId])).Should().Be(1);

        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Purged);
        Time.Waits.Should().Contain(TimeSpan.FromSeconds(3));
        Time.Waits.Should().OnlyContain(wait => wait > TimeSpan.Zero);
        Time.Waits.Sum(wait => wait.TotalSeconds).Should().BeGreaterThanOrEqualTo(3 + (2 * 0.2));
    }

    // Every account the purge changes is a batch of its own, and the pacer waits for it before the next one (spec section
    // 7): a page of many members never spends over the budget in a burst. The classic emulator charges as the service.
    [Fact]
    [Trait(CosmosTestEmulator.TraitName, CosmosTestEmulator.ClassicTrait)]
    public async Task Pacer_WaitsAfterEveryAccountItChanges_NotOncePerPage()
    {
        Assert.SkipUnless(Context.Emulator.IsLikeTheService, CosmosTestEmulator.SkipReasonOnVNext);

        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var accounts = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal) { ownerId };

        for (var index = 0; index < 4; index++)
        {
            var memberId = await CreateBareAccountAsync();
            await GrantAsync(ownerId, memberId, projectKey, AccountRole.Reader);
            accounts.Add(memberId);
        }

        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var waitsBeforeChanges = new System.Collections.Concurrent.ConcurrentQueue<int>();
        storage.CoreInterceptor.BeforeBatch = batch =>
        {
            if (accounts.Any(accountId => batch.Contains(BatchOperationKind.Replace, accountId)))
            {
                waitsBeforeChanges.Enqueue(Time.Waits.Count);
            }

            return Task.FromResult<HttpStatusCode?>(null);
        };

        (await RunAsync(CreateWorker(storage, budget: 100), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Accounts.Should().Be(5);
        waitsBeforeChanges.Should().HaveCount(5);
        waitsBeforeChanges.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems("the pacer waits after each change, before the next one");
    }

    // The request charges of the classic emulator are those of the service: every delete is charged and paced.
    [Fact]
    [Trait(CosmosTestEmulator.TraitName, CosmosTestEmulator.ClassicTrait)]
    public async Task RequestCharges_AreReportedAndPacedAtTheBudget()
    {
        Assert.SkipUnless(Context.Emulator.IsLikeTheService, CosmosTestEmulator.SkipReasonOnVNext);

        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();

        for (var index = 0; index < 60; index++)
        {
            await SeedAsync(organization, $"base.rst.r{index % 3}", $"default.rst.r{index}", ("ViewName", "default"), ("Content", new string('x', 200)));
        }

        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        const int budget = 200;

        (await RunAsync(CreateWorker(budget: budget), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Items.Should().BeEquivalentTo(new System.Collections.Generic.Dictionary<string, int> { ["rst"] = 60 });
        job.Report.RequestCharge.Should().BeGreaterThan(60, "every deleted item costs request units");
        Time.Waits.Sum(wait => wait.TotalSeconds).Should().BeGreaterThanOrEqualTo(0.9 * job.Report.RequestCharge / budget);
    }
}
