#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.KeyValues.Protection;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The purge of a project (spec 2026-12-06, section 7): every partition of the project goes, its access first, while a
// sibling project, a legacy sibling whose name starts with the project's, a project of the same name in another
// organization and every access audit record stay; the point becomes a stub that keeps the name for a few minutes, with
// a receipt and an AccessPointPurged record; its members, invitations, write consents and keys are cleaned up.
public class ProjectPurgeTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task Purge_RemovesEveryPartitionOfTheProject_AndKeepsItsSiblingsTheOtherOrganizationAndTheAccessAudit()
    {
        var (ownerId, organization, baseKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        await SeedProjectAsync(organization, "web", ownerId);
        await SeedProjectAsync(organization, "base", ownerId);

        // a legacy project "web.v2", whose partitions start with "web." too
        await Core.UpsertItemAsync(
            new AccessPointEntity { Key = $"{organization}.web.v2", AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: Cancellation);
        await SeedAsync(organization, "web.v2.rst.crm", "default.rst.crm", ("ViewName", "default"));
        await SeedAsync(organization, "web.v2.kv.default", "kv.k1", ("ViewName", "default"), ("ProjectName", "web.v2"));

        // a project of the same name in another organization
        var (otherOwnerId, other, _) = await CreateOrganizationAsync("web");
        await SeedProjectAsync(other, "web", otherOwnerId);
        var otherItems = await ListItemsAsync(other);

        // a member, an account whose map holds the project though the point's map does not, and invitations
        var memberId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, memberId, webKey, AccountRole.Reader);
        var staleId = await CreateBareAccountAsync(new Dictionary<string, AccountRole> { [webKey] = AccountRole.Contributor, [baseKey] = AccountRole.Reader });
        var pending = await CreateInvitationAsync(webKey, ownerId, InvitationStatus.Pending, "inv_ext_pending");
        var accepted = await CreateInvitationAsync(webKey, ownerId, InvitationStatus.Accepted, "inv_ext_accepted");
        var sibling = await CreateInvitationAsync(baseKey, ownerId, InvitationStatus.Pending, "inv_ext_sibling");

        // what a member let an app write in the project, and in those that stay
        var consents = await CreateWriteConsentAsync(webKey, memberId);
        string[] otherConsents =
        [
            .. await CreateWriteConsentAsync(baseKey, memberId),
            .. await CreateWriteConsentAsync($"{organization}.web.v2", memberId),
            .. await CreateWriteConsentAsync($"{other}.web", memberId),
        ];

        var point = await ReadPointAsync(webKey);
        var deletion = await CreateDeletions().DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();

        var worked = await RunAsync(CreateWorker(), [deletion.DeletionId]);

        worked.Should().Be(1);

        // the job: a Purged receipt with what it removed
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Stage.Should().Be(DeletionStage.Done);
        job.CompletedAt.Should().Be(Time.Now);
        job.TimeToLiveInSeconds.Should().Be((int)TimeSpan.FromDays(14).TotalSeconds);
        job.LeaseUntil.Should().BeNull();
        job.Report.Projects.Should().Be(1);
        job.Report.Machines.Should().Be(2);
        job.Report.Credentials.Should().Be(3);
        job.Report.Items.Should().BeEquivalentTo(SeededProjectItems());
        job.Report.Keys.Should().Be(1);
        job.Report.Archives.Should().Be(2);
        job.Report.Invitations.Should().Be(2);
        job.Report.Accounts.Should().Be(3);
        job.Report.RequestCharge.Should().BeGreaterThan(0);

        // the project's items are gone but for its access audit records; the siblings and the other organization keep all
        var items = await ListItemsAsync(organization);
        var web = items.Where(item => item.PartitionKey.StartsWith("web.", StringComparison.Ordinal) && !item.PartitionKey.StartsWith("web.v2.", StringComparison.Ordinal)).ToList();
        web.Should().NotBeEmpty().And.OnlyContain(item => item.IsAccessAudit);
        web.Where(item => item.PartitionKey == "web.access").Should().HaveCount(4, "two MachineCreated and two MachineDeleted records");
        web.Where(item => item.PartitionKey == "web.federation").Should().ContainSingle();
        items.Count(item => item.PartitionKey.StartsWith("base.", StringComparison.Ordinal) && !item.IsAccessAudit).Should().Be(25);
        items.Where(item => item.PartitionKey.StartsWith("web.v2.", StringComparison.Ordinal)).Should().HaveCount(2);
        (await ListItemsAsync(other)).Should().BeEquivalentTo(otherItems);

        // the point is a stub: its id, key and identity, the stamp with PurgedAt, and a ttl that frees the name
        var stub = await ReadPointAsync(webKey);
        stub.Deletion!.DeletionId.Should().Be(deletion.DeletionId);
        stub.Deletion.PurgedAt.Should().Be(Time.Now);
        stub.TimeToLiveInSeconds.Should().Be(360);
        stub.AccessMap.Should().BeEmpty();
        stub.KeyValues.Should().BeNull();
        stub.Settings.Should().BeNull();
        stub.Instance.Should().Be(point.Instance);
        stub.CreatedAt.Should().Be(point.CreatedAt);

        // the record of the purge, by the system after the window, with the report
        var purged = (await ReadRecordsAsync(webKey)).Single(record => record.Action == AccessAuditAction.AccessPointPurged);
        purged.Actor.Kind.Should().Be(AuditActorKind.System);
        purged.Detail.Should().Be("purged after the restore window");
        purged.NewValue.Should().Contain("\"Machines\":2").And.Contain("\"Credentials\":3");

        // the keys by the point's policy and instance, the archives under the project's folder, the registration of the
        // client credentials at the identity provider
        Eraser.Calls.Should().ContainSingle().Which.Scope.Should().Be(new KeyValueScope(organization, "web", point.Instance));
        Archives.Prefixes.Should().Equal($"{organization}/web/");
        IdentityProvider.Calls.Where(call => call.StartsWith("delete:", StringComparison.Ordinal)).Should().ContainSingle();

        // the project's invitations are gone, the pending one revoked at the provider first
        (await ExistsInCoreAsync(pending.Id)).Should().BeFalse();
        (await ExistsInCoreAsync(accepted.Id)).Should().BeFalse();
        (await ExistsInCoreAsync(sibling.Id)).Should().BeTrue();
        InvitationSender.Revoked.Should().Equal("inv_ext_pending");

        // so are the write consents and their requests
        (await Task.WhenAll(consents.Select(ExistsInCoreAsync))).Should().OnlyContain(exists => !exists);
        (await Task.WhenAll(otherConsents.Select(ExistsInCoreAsync))).Should().OnlyContain(exists => exists);

        // every account loses the project, the one outside the point's map too; nothing else
        (await ReadAccountAsync(ownerId))!.AccessMap.Keys.Should().BeEquivalentTo([organization, baseKey]);
        (await ReadAccountAsync(memberId))!.AccessMap.Should().BeEmpty();
        (await ReadAccountAsync(staleId))!.AccessMap.Keys.Should().BeEquivalentTo([baseKey]);

        // the name is not free while the stub lives
        var create = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = organization, Project = "web", OwnerId = ownerId },
            AccessCaller.Account(ownerId));
        (await create.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.AccessPointExists);
    }

    // Legacy projects named like a partition kind: "web.kv" and "web.rst" next to "web" share prefixes with its key/value
    // pairs ("web.kv.default") and its responsibilities ("web.rst.crm"), and even whole partitions ("web.kv.meta" holds the
    // pairs of the view "meta" of "web" and the views of "web.kv"). Whichever is purged takes its own items only.
    [Theory]
    [InlineData("web")]
    [InlineData("web.kv")]
    [InlineData("web.rst")]
    public async Task Purge_AmongLegacyProjectsNamedLikeAPartition_RemovesTheItemsOfItsProjectOnly(string purged)
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync("web");
        await CreateLegacyProjectAsync(organization, "web.kv", ownerId);
        await CreateLegacyProjectAsync(organization, "web.rst", ownerId);
        var itemsOf = new Dictionary<string, List<StoredItem>>(StringComparer.Ordinal);

        foreach (var project in new[] { "web", "web.kv", "web.rst" })
        {
            var before = await ListItemsAsync(organization);
            await SeedProjectAsync(organization, project, ownerId);

            if (project == "web")
            {
                await SeedAsync(organization, "web.kv.meta", "kv.k1", ("ViewName", "meta"), ("ProjectName", "web"));
                await SeedAsync(organization, "web.kv.federation", "kv.k1", ("ViewName", "federation"), ("ProjectName", "web"));
                await SeedAsync(organization, "web.rst.meta", "default.rst.meta", ("ViewName", "default"), ("ProjectName", "web"));
            }

            itemsOf[project] = (await ListItemsAsync(organization)).Except(before).Where(item => !item.IsAccessAudit).ToList();
        }

        itemsOf.Values.Should().OnlyContain(items => items.Count >= 25);
        var deletion = await CreateDeletions().DeleteAccessPointAsync($"{organization}.{purged}", AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();

        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);

        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Machines.Should().Be(2);
        job.Report.Credentials.Should().Be(3);
        (await ListItemsAsync(organization)).Where(item => !item.IsAccessAudit).Should().BeEquivalentTo(
            itemsOf.Where(entry => entry.Key != purged).SelectMany(entry => entry.Value));
    }

    [Fact]
    public async Task PurgeRequest_PurgesOnceTheSettlingTimeHasPassed_AsTheOwnersPurgeAtOnce()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        await SeedAsync(organization, "web.rst.crm", "default.rst.crm", ("ViewName", "default"));
        var deletions = CreateDeletions();
        var deletion = await deletions.DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), Cancellation);
        await deletions.RequestAccessPointPurgeAsync(webKey, AccessCaller.Account(ownerId), Cancellation);

        // within the settling time nothing starts
        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(0);
        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Pending);

        Time.Advance(TimeSpan.FromMinutes(3));
        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);

        (await ReadJobAsync(deletion.DeletionId)).Status.Should().Be(DeletionStatus.Purged);
        (await ListItemsAsync(organization)).Should().NotContain(item => item.PartitionKey == "web.rst.crm");
        var purged = (await ReadRecordsAsync(webKey)).Single(record => record.Action == AccessAuditAction.AccessPointPurged);
        purged.Actor.Kind.Should().Be(AuditActorKind.Account);
        purged.Actor.Id.Should().Be(ownerId);
        purged.Detail.Should().Be("purged at once");
    }
}
