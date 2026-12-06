using System;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The reads of deletions: the receipt of one deletion (who reads it, and how much), the open deletions of an account,
// the state the gate reads, and the preview's counts.
public class DeletionReadTests(Startup startup)
    : DeletionTestsBase(startup)
{
    private IAnnotationService Annotations => Context.Services.GetRequiredService<IAnnotationService>();

    [Fact]
    public async Task GetAccessPointDeletion_OwnersGetTheDetails_MembersOnlyTheNotice_StrangersNothing()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var readerId = await CreateBareAccountAsync();
        var strangerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, readerId, projectKey, AccountRole.Reader);
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var ofOwner = await service.GetAccessPointDeletionAsync(organization, null, ownerId, TestContext.Current.CancellationToken);
        var ofReader = await service.GetAccessPointDeletionAsync(projectKey, null, readerId, TestContext.Current.CancellationToken);
        var ofStranger = await service.GetAccessPointDeletionAsync(organization, null, strangerId, TestContext.Current.CancellationToken);
        var byId = await service.GetAccessPointDeletionAsync(organization, deletion.DeletionId, ownerId, TestContext.Current.CancellationToken);

        ofOwner!.DeletionId.Should().Be(deletion.DeletionId);
        ofOwner.Projects.Should().Equal(projectKey);
        ofOwner.Progress.Should().NotBeNull();
        ofOwner.CanRestore.Should().BeTrue();

        // ancestor first: a member of a project of the deleted organization reads the organization's deletion, reduced
        ofReader!.DeletionId.Should().Be(deletion.DeletionId);
        ofReader.Kind.Should().Be(DeletionTargetKind.Organization);
        ofReader.Projects.Should().BeNull();
        ofReader.Report.Should().BeNull();
        ofReader.Progress.Should().BeNull();
        ofReader.CanRestore.Should().BeFalse();

        ofStranger.Should().BeNull();
        byId!.DeletionId.Should().Be(deletion.DeletionId);
    }

    [Fact]
    public async Task Receipts_AreNotReadByTheOwnersOfARecreatedName_ButByWhoDeleted()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var projectKey = await CreateProjectAsync(organization, ownerId, "web");
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await SimulatePurgeAsync(deletion.DeletionId, projectKey, ownerId);

        // the organization's Owner creates a project of the same name again: a new instance
        var newOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, newOwnerId, organization, AccountRole.Owner);
        await CreateProjectAsync(organization, newOwnerId, "web");
        var recreated = await ReadPointAsync(projectKey);
        recreated.Instance.Should().MatchRegex("^[0-9a-f]{12}$").And.NotBe((await ReadJobAsync(deletion.DeletionId)).TargetInstance);

        var ofNewOwner = await service.GetAccessPointDeletionAsync(projectKey, null, newOwnerId, TestContext.Current.CancellationToken);
        var ofNewOwnerById = await service.GetAccessPointDeletionAsync(projectKey, deletion.DeletionId, newOwnerId, TestContext.Current.CancellationToken);
        var ofDeleter = await service.GetAccessPointDeletionAsync(projectKey, deletion.DeletionId, ownerId, TestContext.Current.CancellationToken);
        var deletions = await service.GetDeletionsAsync(newOwnerId, TestContext.Current.CancellationToken);

        ofNewOwner.Should().BeNull();
        ofNewOwnerById.Should().BeNull();
        ofDeleter!.Status.Should().Be(DeletionStatus.Purged);
        ofDeleter.CanRestore.Should().BeFalse();
        deletions.Should().BeEmpty();
    }

    [Fact]
    public async Task AccessAudit_OfARecreatedName_StartsAtItsCreation()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var projectKey = await CreateProjectAsync(organization, ownerId, "web");
        var memberId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, memberId, projectKey, AccountRole.Reader);
        var deletion = await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await SimulatePurgeAsync(deletion.DeletionId, projectKey, ownerId);
        var log = Context.Services.GetRequiredService<IAccessAuditLog>();
        var before = await log.QueryAsync(organization, new AccessAuditQuery { Project = "web" }, TestContext.Current.CancellationToken);

        await CreateProjectAsync(organization, ownerId, "web");
        var after = await log.QueryAsync(organization, new AccessAuditQuery { Project = "web" }, TestContext.Current.CancellationToken);

        before.Items.Select(entry => entry.Action).Should().Contain(AccessAuditAction.AccessPointDeleted, "the old project's trail stays until a project of its name exists again");
        after.Items.Select(entry => entry.Action).Should().Equal(AccessAuditAction.AccessPointCreated);
        after.Items[0].Time.Should().Be((await ReadPointAsync(projectKey)).CreatedAt!.Value);
    }

    [Fact]
    public async Task GetDeletions_ListsTheOpenDeletionsTheAccountManages_NewestFirst()
    {
        var (ownerId, organization, baseKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId);
        var adminKey = await CreateProjectAsync(organization, ownerId);
        var projectOwnerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, projectOwnerId, webKey, AccountRole.Owner);
        await GrantAsync(ownerId, projectOwnerId, adminKey, AccountRole.Administrator);
        var service = CreateService();
        var first = await service.DeleteAccessPointAsync(baseKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await service.DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        Clock.Advance(TimeSpan.FromMinutes(1));
        await service.DeleteAccessPointAsync(adminKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.RestoreAccessPointAsync(adminKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var ofOrganizationOwner = await service.GetDeletionsAsync(ownerId, TestContext.Current.CancellationToken);
        var ofProjectOwner = await service.GetDeletionsAsync(projectOwnerId, TestContext.Current.CancellationToken);

        ofOrganizationOwner.Select(deletion => deletion.DeletionId).Should().Equal(second.DeletionId, first.DeletionId);
        ofOrganizationOwner.Should().OnlyContain(deletion => deletion.CanRestore);
        ofProjectOwner.Select(deletion => deletion.Key).Should().Equal(webKey);
    }

    [Fact]
    public async Task StateReader_ReadsTheStampsAncestorFirst()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var otherKey = await CreateProjectAsync(organization, ownerId);
        await CreateResponsibilityAsync(organization, "base", "hidden");
        var service = CreateService();
        var reader = new CosmosDeletionStateReader(Repositories, Context.Services.GetRequiredService<IOptions<System.Text.Json.JsonSerializerOptions>>(), new MemoryCache(new MemoryCacheOptions()));
        var view = await service.DeleteViewAsync(organization, "base", "hidden", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var active = await reader.GetStateAsync(organization, "base", allowCached: true, TestContext.Current.CancellationToken);
        var organizationDeletion = await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var cached = await reader.GetStateAsync(organization, "base", allowCached: true, TestContext.Current.CancellationToken);
        var fresh = await reader.GetStateAsync(organization, "base", allowCached: false, TestContext.Current.CancellationToken);
        var missing = await reader.GetStateAsync(organization, "missing", allowCached: false, TestContext.Current.CancellationToken);
        var deletedKeys = await reader.GetDeletedKeysAsync([projectKey, otherKey, organization, "nobody.home"], TestContext.Current.CancellationToken);

        active.Find().Should().BeNull();
        active.Find("hidden")!.DeletionId.Should().Be(view.DeletionId);
        active.ProjectInstance.Should().Be((await ReadPointAsync(projectKey)).Instance);
        active.OrganizationCreatedAt.Should().NotBeNull();
        cached.Find().Should().BeNull("a cached state settles within a minute");
        fresh.Find()!.DeletionId.Should().Be(organizationDeletion.DeletionId);
        fresh.Find("hidden")!.Kind.Should().Be(DeletionTargetKind.Organization, "the organization's stamp wins");
        missing.ProjectExists.Should().BeFalse();
        deletedKeys.Should().BeEquivalentTo(new[] { projectKey, otherKey, organization });
    }

    [Fact]
    public async Task Preview_CountsTheProjectAndListsEveryProjectOfTheOrganization()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var hiddenKey = await CreateProjectAsync(organization, ownerId);
        var memberId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, memberId, projectKey, AccountRole.Reader);
        await GrantAsync(ownerId, memberId, hiddenKey, AccountRole.Owner);
        await Access.RemoveMemberAsync(hiddenKey, ownerId, AccessCaller.Account(ownerId));
        await CreateResponsibilityAsync(organization, "base", "first");
        await CreateResponsibilityAsync(organization, "base", "second");
        var service = CreateService();

        var project = await service.PreviewAccessPointAsync(projectKey, TestContext.Current.CancellationToken);
        var view = await service.PreviewViewAsync(organization, "base", "first", TestContext.Current.CancellationToken);
        var whole = await service.PreviewAccessPointAsync(organization, TestContext.Current.CancellationToken);

        project.Should().BeEquivalentTo(new
        {
            Kind = DeletionTargetKind.Project,
            Key = projectKey,
            Views = 3,
            Annotations = 2,
            Members = 2,
            Machines = 0,
            Invitations = 0,
            CountedAt = Clock.Now,
        });
        view.Should().BeEquivalentTo(new { Kind = DeletionTargetKind.View, Key = $"{projectKey}.first", Views = 1, Annotations = 1 });
        whole.Projects.Should().BeEquivalentTo(new[] { projectKey, hiddenKey }, "every project, members or not");
        whole.Members.Should().Be(2);
        whole.Annotations.Should().Be(2);
    }

    [Fact]
    public async Task Preview_OfADeletedTarget_IsItsDeletion()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var service = CreateService();
        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var ofProject = () => service.PreviewAccessPointAsync(projectKey, TestContext.Current.CancellationToken);
        var ofOrganization = () => service.PreviewAccessPointAsync(organization, TestContext.Current.CancellationToken);

        (await ofProject.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.OrganizationDeleted);
        (await ofOrganization.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.OrganizationDeleted);
    }

    // What the worker's purge leaves of a project, enough for these reads: the job Purged with its receipt, the point
    // gone (its stub expired), and the key out of the accounts.
    private async Task SimulatePurgeAsync(string deletionId, string projectKey, params string[] accountIds)
    {
        var job = await ReadJobAsync(deletionId);
        await ReplaceJobAsync(job with
        {
            Status = DeletionStatus.Purged,
            Stage = DeletionStage.Done,
            CompletedAt = Clock.Now,
            TimeToLiveInSeconds = DeletionTiming.ReceiptTimeToLiveSeconds,
        });
        await DeletePointAsync(projectKey);

        foreach (var accountId in accountIds)
        {
            var account = (await Core.ReadItemAsync<AccountEntity>(accountId, new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition))).Resource;
            account.AccessMap.Remove(projectKey);
            await Core.ReplaceItemAsync(account, accountId, new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition));
        }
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
