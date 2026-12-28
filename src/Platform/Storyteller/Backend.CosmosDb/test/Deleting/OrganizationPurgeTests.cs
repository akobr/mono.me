#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The purge of an organization (spec 2026-12-06, sections 7 and 8): the access of every project goes before any data,
// the open jobs of its projects and views are superseded, its project points are deleted and its own point becomes a
// stub; an organization bound to a dedicated Managed HSM keeps its name until the binding is removed.
public class OrganizationPurgeTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task Purge_RemovesTheAccessOfEveryProjectBeforeAnyData_AndSupersedesTheJobsOfItsProjectsAndViews()
    {
        var (ownerId, organization, baseKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var apiKey = await CreateProjectAsync(organization, ownerId, "api");
        await SeedProjectAsync(organization, "base", ownerId);
        await SeedProjectAsync(organization, "web", ownerId);
        await SeedAsync(organization, "api.rst.crm", "default.rst.crm", ("ViewName", "default"));
        var memberId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, memberId, webKey, AccountRole.Contributor);
        var organizationInvitation = await CreateInvitationAsync(organization, ownerId);
        var projectInvitation = await CreateInvitationAsync(webKey, ownerId);
        var (otherOwnerId, other, _) = await CreateOrganizationAsync();
        await SeedProjectAsync(other, "base", otherOwnerId);
        var otherItems = await ListItemsAsync(other);
        string[] consents = [.. await CreateWriteConsentAsync(webKey, memberId), .. await CreateWriteConsentAsync(baseKey, ownerId)];
        var otherConsents = await CreateWriteConsentAsync($"{other}.base", memberId);

        // a view and a project deleted on their own before the organization
        var deletions = CreateDeletions();
        var view = await deletions.DeleteViewAsync(organization, "web", Staging, AccessCaller.Account(ownerId), Cancellation);
        var api = await deletions.DeleteAccessPointAsync(apiKey, AccessCaller.Account(ownerId), Cancellation);
        var deletion = await deletions.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var storage = new InterceptedRepositoryProvider(Repositories);

        (await RunAsync(CreateWorker(storage), [view.DeletionId, api.DeletionId, deletion.DeletionId])).Should().Be(1);

        // the organization's job ends Purged; its descendants' open jobs are Purged with it
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Projects.Should().Equal(apiKey, baseKey, webKey);
        job.Report.Projects.Should().Be(3);
        job.Report.Machines.Should().Be(4);
        job.Report.Credentials.Should().Be(6);
        job.Report.Items.Values.Sum().Should().Be(41);
        job.Report.Keys.Should().Be(3);
        job.Report.Invitations.Should().Be(2);
        job.Report.Accounts.Should().Be(2);
        foreach (var descendant in new[] { view.DeletionId, api.DeletionId })
        {
            var superseded = await ReadJobAsync(descendant);
            superseded.Status.Should().Be(DeletionStatus.Purged);
            superseded.SupersededBy.Should().Be(deletion.DeletionId);
            superseded.TimeToLiveInSeconds.Should().BeGreaterThan(0);
        }

        // the access of every project (machines, certificates, issuers) is gone before the first item of data
        var batches = storage.Interceptor.Batches;
        var access = batches.Where(IsAccessPartition).ToList();
        var data = batches.Where(IsDataDelete).ToList();
        access.Should().NotBeEmpty();
        data.Should().NotBeEmpty();
        access.Max(batch => batch.End).Should().BeLessThan(data.Min(batch => batch.Start));
        Eraser.Calls.Select(call => call.Scope.Project).Should().Equal("api", "base", "web");
        Archives.Prefixes.Should().Equal($"{organization}/");

        // nothing of the organization is left but its access audit records; the other organization keeps everything
        (await ListItemsAsync(organization)).Should().OnlyContain(item => item.IsAccessAudit);
        (await ListItemsAsync(other)).Should().BeEquivalentTo(otherItems);

        // the project points are deleted, the organization's point is a stub with its ttl
        (await ReadPointAsync(baseKey)).Should().BeNull();
        (await ReadPointAsync(webKey)).Should().BeNull();
        (await ReadPointAsync(apiKey)).Should().BeNull();
        var stub = await ReadPointAsync(organization);
        stub.Deletion!.PurgedAt.Should().Be(Time.Now);
        stub.TimeToLiveInSeconds.Should().Be(360);
        (await ReadRecordsAsync(organization)).Should().Contain(record => record.Action == AccessAuditAction.AccessPointPurged);

        // the accounts, the invitations and the write consents of every project
        (await ReadAccountAsync(ownerId))!.AccessMap.Should().BeEmpty();
        (await ReadAccountAsync(memberId))!.AccessMap.Should().BeEmpty();
        (await ExistsInCoreAsync(organizationInvitation.Id)).Should().BeFalse();
        (await ExistsInCoreAsync(projectInvitation.Id)).Should().BeFalse();
        (await Task.WhenAll(consents.Select(ExistsInCoreAsync))).Should().OnlyContain(exists => !exists);
        (await Task.WhenAll(otherConsents.Select(ExistsInCoreAsync))).Should().OnlyContain(exists => exists);
        (await ReadAccountAsync(otherOwnerId))!.AccessMap.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Purge_OfAnOrganizationBoundToAManagedHsm_KeepsItsNameUntilTheBindingIsGone()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var deletion = await CreateDeletions().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        var options = new KeyValueOptions();
        options.Protection.OrganizationManagedHsms[organization] = "https://bound.managedhsm.azure.net/";

        (await RunAsync(CreateWorker(keyValueOptions: options), [deletion.DeletionId])).Should().Be(1);

        var stub = await ReadPointAsync(organization);
        stub.Deletion!.PurgedAt.Should().NotBeNull();
        stub.TimeToLiveInSeconds.Should().BeNull("the binding holds the name");
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
        job.Report.Notes.Should().ContainSingle().Which.Should().Contain($"KeyValues:Protection:OrganizationManagedHsms:{organization}");

        // while the binding is configured, every run leaves the name reserved
        await RunAsync(CreateWorker(keyValueOptions: options), []);
        (await ReadPointAsync(organization)).TimeToLiveInSeconds.Should().BeNull();

        // once an operator removed it, the next run releases the name
        options.Protection.OrganizationManagedHsms.Remove(organization);
        await RunAsync(CreateWorker(keyValueOptions: options), []);
        (await ReadPointAsync(organization)).TimeToLiveInSeconds.Should().Be(360);
    }
}
