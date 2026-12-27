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

    private IViewService Views => Context.Services.GetRequiredService<IViewService>();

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

    // Who deleted a target reads its deletion at any time, but only the notice once they may no longer restore or purge
    // it: an Owner of the organization who deleted a project and was then removed from the organization.
    [Fact]
    public async Task GetAccessPointDeletion_OfWhoDeletedButNoLongerManagesTheTarget_IsOnlyTheNotice()
    {
        var (deleterId, organization, _) = await CreateOrganizationAsync();
        var ownerId = await CreateBareAccountAsync();
        await GrantAsync(deleterId, ownerId, organization, AccountRole.Owner);
        var projectKey = await CreateProjectAsync(organization, ownerId);
        (await ReadPointAsync(projectKey)).AccessMap.Should().NotContainKey(deleterId, "the deleter manages the project through the organization only");
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(deleterId), TestContext.Current.CancellationToken);
        await Access.RemoveMemberAsync(organization, deleterId, AccessCaller.Account(ownerId));

        var ofDeleter = await service.GetAccessPointDeletionAsync(projectKey, deletion.DeletionId, deleterId, TestContext.Current.CancellationToken);
        var ofOwner = await service.GetAccessPointDeletionAsync(projectKey, deletion.DeletionId, ownerId, TestContext.Current.CancellationToken);

        ofDeleter.Should().NotBeNull("who deleted the target reads its deletion at any time");
        ofDeleter!.DeletionId.Should().Be(deletion.DeletionId);
        ofDeleter.DeletedBy!.Id.Should().Be(deleterId);
        ofDeleter.CanRestore.Should().BeFalse();
        ofDeleter.Projects.Should().BeNull();
        ofDeleter.Progress.Should().BeNull();
        ofDeleter.Report.Should().BeNull();
        ofOwner!.Progress.Should().NotBeNull("an Owner of the organization may restore it");
        ofOwner.CanRestore.Should().BeTrue();
    }

    // The receipt of a restored organization lists its projects only to those who still manage it, not to who deleted it
    // after the organization's other Owner removed them.
    [Fact]
    public async Task GetAccessPointDeletion_OfARestoredOrganization_GivesItsProjectsOnlyToItsOwners()
    {
        var (deleterId, organization, projectKey) = await CreateOrganizationAsync();
        var ownerId = await CreateBareAccountAsync();
        await GrantAsync(deleterId, ownerId, organization, AccountRole.Owner);
        var service = CreateService();
        var deletion = await service.DeleteAccessPointAsync(organization, AccessCaller.Account(deleterId), TestContext.Current.CancellationToken);
        await service.RestoreAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await Access.RemoveMemberAsync(organization, deleterId, AccessCaller.Account(ownerId));

        var ofDeleter = await service.GetAccessPointDeletionAsync(organization, deletion.DeletionId, deleterId, TestContext.Current.CancellationToken);
        var ofOwner = await service.GetAccessPointDeletionAsync(organization, deletion.DeletionId, ownerId, TestContext.Current.CancellationToken);

        ofDeleter.Should().NotBeNull("who deleted the target reads its deletion at any time");
        ofDeleter!.Status.Should().Be(DeletionStatus.Restored);
        ofDeleter.Projects.Should().BeNull();
        ofDeleter.Progress.Should().BeNull();
        ofDeleter.Report.Should().BeNull();
        ofDeleter.CanRestore.Should().BeFalse();
        ofOwner!.Projects.Should().Equal(projectKey);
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

    // A legacy project "web.v2", whose partitions start with "web." too: the purge of "web" skips them, so the preview, the
    // lookup of a view and the discovery of views leave them out as well (an Owner of "web" learns nothing of "web.v2").
    [Fact]
    public async Task Preview_ViewLookupAndDiscovery_LeaveOutTheDataOfALegacyDottedSibling()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync("web");
        await Core.UpsertItemAsync(
            new AccessPointEntity { Key = $"{organization}.web.v2", AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
        await CreateResponsibilityAsync(organization, "web", "first");
        await CreateResponsibilityAsync(organization, "web.v2", "first");
        await CreateResponsibilityAsync(organization, "web.v2", "beta");
        var service = CreateService();

        var project = await service.PreviewAccessPointAsync(projectKey, TestContext.Current.CancellationToken);
        var view = await service.PreviewViewAsync(organization, "web", "first", TestContext.Current.CancellationToken);
        var whole = await service.PreviewAccessPointAsync(organization, TestContext.Current.CancellationToken);
        var previewOfSiblingsView = () => service.PreviewViewAsync(organization, "web", "beta", TestContext.Current.CancellationToken);
        var deleteOfSiblingsView = () => service.DeleteViewAsync(organization, "web", "beta", AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var discovered = await Views.GetViewsAsync(organization, "web", discover: true);

        project.Annotations.Should().Be(1, "the annotations of web.v2 are not web's");
        project.Views.Should().Be(2, "default and first; beta is a view of web.v2 only");
        view.Annotations.Should().Be(1);
        whole.Projects.Should().BeEquivalentTo(new[] { projectKey, $"{organization}.web.v2" });
        whole.Annotations.Should().Be(3);
        whole.Views.Should().Be(2 + 3, "each project's views once: default and first of web, default, first and beta of web.v2");
        await previewOfSiblingsView.Should().ThrowAsync<NotFoundException>();
        await deleteOfSiblingsView.Should().ThrowAsync<NotFoundException>();
        (await ReadPointAsync(projectKey)).DeletedViews.Should().BeNullOrEmpty();
        discovered.Select(entry => entry.Name).Should().BeEquivalentTo(new[] { "default", "first" });
    }

    // A legacy project "web.rst", whose prefix the responsibilities of "web" have ("web.rst.billing"): each of the two sees
    // its own data in the preview, the lookup of a view and the discovery, whichever name is the longer one.
    [Theory]
    [InlineData("web", "first", "beta")]
    [InlineData("web.rst", "beta", "first")]
    public async Task Preview_ViewLookupAndDiscovery_NextToALegacyProjectNamedLikeAPartition_CountTheirOwnData(string project, string view, string viewOfTheOther)
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync("web");
        await Core.UpsertItemAsync(
            new AccessPointEntity { Key = $"{organization}.web.rst", AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
        await CreateResponsibilityAsync(organization, "web", "first");
        await CreateResponsibilityAsync(organization, "web.rst", "beta");
        var service = CreateService();

        var preview = await service.PreviewAccessPointAsync($"{organization}.{project}", TestContext.Current.CancellationToken);
        var previewOfView = await service.PreviewViewAsync(organization, project, view, TestContext.Current.CancellationToken);
        var previewOfTheOthersView = () => service.PreviewViewAsync(organization, project, viewOfTheOther, TestContext.Current.CancellationToken);
        var discovered = await Views.GetViewsAsync(organization, project, discover: true);

        preview.Annotations.Should().Be(1);
        preview.Views.Should().Be(2);
        previewOfView.Annotations.Should().Be(1);
        await previewOfTheOthersView.Should().ThrowAsync<NotFoundException>();
        discovered.Select(entry => entry.Name).Should().BeEquivalentTo(new[] { "default", view });
    }

    // The instance that serves the delete or the restore of an organization forgets its copies of the projects too: a
    // machine that calls it again is refused, or served, at once.
    [Fact]
    public async Task DeleteAndRestoreOfAnOrganization_EvictTheCachedStatesOfItsProjects()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var otherKey = await CreateProjectAsync(organization, ownerId, "other");
        var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(cache: cache);
        var reader = new CosmosDeletionStateReader(Repositories, Context.Services.GetRequiredService<IOptions<System.Text.Json.JsonSerializerOptions>>(), cache);
        Task<DeletionState> ReadCachedAsync(string project) => reader.GetStateAsync(organization, project, allowCached: true, TestContext.Current.CancellationToken);

        (await ReadCachedAsync("base")).IsDeleted().Should().BeFalse();
        (await ReadCachedAsync("other")).IsDeleted().Should().BeFalse();

        var deletion = await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        deletion.Projects.Should().BeEquivalentTo(new[] { projectKey, otherKey });
        (await ReadCachedAsync("base")).Find()!.DeletionId.Should().Be(deletion.DeletionId);
        (await ReadCachedAsync("other")).Find()!.DeletionId.Should().Be(deletion.DeletionId);

        await service.RestoreAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await ReadCachedAsync("base")).IsDeleted().Should().BeFalse();
        (await ReadCachedAsync("other")).IsDeleted().Should().BeFalse();
    }

    // An organization's name never holds a dot: "a.b" with "c" would read the points of "a" with "b.c" and share their
    // copy in the cache, so a dotted organization reads as missing and is never cached.
    [Fact]
    public async Task StateReader_OfADottedOrganization_IsMissing_AndLeavesTheCopyOfTheLegacyProjectAlone()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await Core.UpsertItemAsync(
            new AccessPointEntity { Key = $"{organization}.legacy.v2", AccessMap = new() { [ownerId] = AccountRole.Owner } },
            new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
        var deletion = await CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new CosmosDeletionStateReader(Repositories, Context.Services.GetRequiredService<IOptions<System.Text.Json.JsonSerializerOptions>>(), cache);

        var dotted = await reader.GetStateAsync($"{organization}.legacy", "v2", allowCached: true, TestContext.Current.CancellationToken);
        var cachedAfterDotted = cache.Count;
        var legacy = await reader.GetStateAsync(organization, "legacy.v2", allowCached: true, TestContext.Current.CancellationToken);

        dotted.OrganizationExists.Should().BeFalse();
        dotted.ProjectExists.Should().BeFalse();
        dotted.IsDeleted().Should().BeFalse();
        cachedAfterDotted.Should().Be(0, "nothing is cached for a dotted organization");
        legacy.Find()!.DeletionId.Should().Be(deletion.DeletionId, "the organization's stamp, not a copy the dotted read left");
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
