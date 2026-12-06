using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

using Permission = _42.Platform.Storyteller.Accessing.Model.Permission;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// The access model next to deletions (spec 2026-12-06, sections 3 and 6): the caller's lists leave deleted points and the
// projects of a deleted organization out, and every change of a deleted target or of a project of a deleted organization
// is refused with its stamp, but only after the caller's role is decided: everyone else gets today's refusal.
public class DeletedTargetAccessTests(Startup startup)
    : DeletionTestsBase(startup)
{
    [Fact]
    public async Task Lists_LeaveOutDeletedPoints_AndEveryProjectOfADeletedOrganization()
    {
        var (ownerId, organization, baseKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var keepKey = await CreateProjectAsync(organization, ownerId, "keep");
        var otherOrganization = NewName("do");
        await Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = otherOrganization, Project = "other", OwnerId = ownerId },
            AccessCaller.Account(ownerId));
        var service = CreateService();

        await service.DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await Access.GetAccessPointsAsync(ownerId)).Select(point => point.Key).Should().BeEquivalentTo(
            organization, baseKey, keepKey, otherOrganization, $"{otherOrganization}.other");
        (await Access.GetProjectsAsync(ownerId)).Select(project => project.Key).Should().BeEquivalentTo(baseKey, keepKey, $"{otherOrganization}.other");

        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        (await Access.GetAccessPointsAsync(ownerId)).Select(point => point.Key).Should().BeEquivalentTo(otherOrganization, $"{otherOrganization}.other");
        (await Access.GetProjectsAsync(ownerId)).Select(project => project.Key).Should().BeEquivalentTo($"{otherOrganization}.other");

        // internal callers still read a deleted point, with its own stamp
        (await Access.GetAccessPointAsync(organization)).Deletion.Should().NotBeNull();
        (await Access.GetAccessPointAsync(webKey)).Deletion!.Kind.Should().Be(DeletionTargetKind.Project);
        (await Access.GetAccessPointAsync(baseKey)).Deletion.Should().BeNull("a project of a deleted organization carries no stamp of its own");
    }

    [Fact]
    public async Task ChangesOfADeletedProject_AreProjectDeleted_ForWhoMayMakeThem_AndTheRoleRefusalForEveryoneElse()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var memberId = await CreateBareAccountAsync();
        var strangerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, memberId, projectKey, AccountRole.Contributor);
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var pointBefore = await ReadPointAsync(projectKey);
        var recordsBefore = (await ReadRecordsAsync(projectKey)).Count;
        var owner = AccessCaller.Account(ownerId);

        await ShouldBeDeletedAsync(() => Access.GetMembersAsync(projectKey, ownerId), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => GrantAsync(ownerId, strangerId, projectKey, AccountRole.Reader), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => GrantAsync(ownerId, memberId, projectKey, AccountRole.Contributor), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(
            () => Access.RevokePermissionAsync(new Permission { CreatedById = ownerId, AccountId = memberId, AccessPointKey = projectKey, Role = AccountRole.Contributor }, owner),
            ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Access.SetMemberRoleAsync(projectKey, memberId, AccountRole.Reader, owner), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Access.RemoveMemberAsync(projectKey, memberId, owner), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Access.RemoveMemberAsync(projectKey, memberId, AccessCaller.Account(memberId)), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Access.JoinAccessPointAsync(projectKey, strangerId, AccountRole.Reader, AccessCaller.Account(strangerId)), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Access.UpdateAccessPointAsync(projectKey, new AccessPointUpdate { Description = "new" }, owner), ErrorCodes.ProjectDeleted);

        // a caller without the role gets the refusal of an active project, and no word of the deletion
        var members = () => Access.GetMembersAsync(projectKey, strangerId);
        var grant = () => GrantAsync(memberId, strangerId, projectKey, AccountRole.Reader);
        var setRole = () => Access.SetMemberRoleAsync(projectKey, ownerId, AccountRole.Reader, AccessCaller.Account(memberId));
        (await members.Should().ThrowAsync<AccessDeniedException>()).Which.Message.Should().NotContain("deleted");
        (await grant.Should().ThrowAsync<AccessDeniedException>()).Which.Message.Should().NotContain("deleted");
        (await setRole.Should().ThrowAsync<AccessDeniedException>()).Which.Message.Should().NotContain("deleted");

        var pointAfter = await ReadPointAsync(projectKey);
        pointAfter.AccessMap.Should().BeEquivalentTo(pointBefore.AccessMap);
        pointAfter.Description.Should().Be(pointBefore.Description);
        (await ReadRecordsAsync(projectKey)).Should().HaveCount(recordsBefore, "nothing was changed, so nothing was recorded");
        (await Access.GetAccountAsync(strangerId)).AccessMap.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangesOfAProjectOfADeletedOrganization_AreOrganizationDeleted()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var memberId = await CreateBareAccountAsync();
        await CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var owner = AccessCaller.Account(ownerId);
        var access = new CosmosAccessService(Repositories, Context.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<System.Text.Json.JsonSerializerOptions>>());

        await ShouldBeDeletedAsync(() => Access.GetMembersAsync(projectKey, ownerId), ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(() => Access.GetMembersAsync(organization, ownerId), ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(() => GrantAsync(ownerId, memberId, projectKey, AccountRole.Reader), ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(() => GrantAsync(ownerId, memberId, organization, AccountRole.Reader), ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(() => Access.UpdateAccessPointAsync(projectKey, new AccessPointUpdate { Description = "new" }, owner), ErrorCodes.OrganizationDeleted);

        // before any credential exists at a provider (this service has no machine service at all)
        await ShouldBeDeletedAsync(
            () => access.CreateMachineAccessAsync(new MachineAccessCreate { Organization = organization, Project = "base", Scopes = [MachineScope.AnnotationRead] }, owner),
            ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(() => access.ResetMachineAccessAsync(organization, "base", Guid.NewGuid().ToString(), owner), ErrorCodes.OrganizationDeleted);

        (await Access.GetAccountAsync(memberId)).AccessMap.Should().BeEmpty();
    }

    [Fact]
    public async Task MachinesOfADeletedProject_GetNoNewCredential_ButOfAnActiveOneAreNotTouched()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var otherKey = await CreateProjectAsync(organization, ownerId, "other");
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var access = new CosmosAccessService(Repositories, Context.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<System.Text.Json.JsonSerializerOptions>>());
        var owner = AccessCaller.Account(ownerId);

        await ShouldBeDeletedAsync(
            () => access.CreateMachineAccessAsync(new MachineAccessCreate { Organization = organization, Project = "base", Scopes = [MachineScope.AnnotationRead] }, owner),
            ErrorCodes.ProjectDeleted);

        // the active sibling passes the check and reaches its (missing) machine
        var reset = () => access.ResetMachineAccessAsync(organization, otherKey.Split('.')[1], Guid.NewGuid().ToString(), owner);
        await reset.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task WholeDocumentWriters_RefuseADeletedProjectAndAProjectOfADeletedOrganization()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var service = CreateService();
        await service.DeleteAccessPointAsync(webKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var machinePolicies = new CosmosMachineAuthenticationPolicyStore(Repositories, Context.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<System.Text.Json.JsonSerializerOptions>>(), new MemoryCache(new MemoryCacheOptions()));
        var keyValuePolicies = new CosmosKeyValuePolicyStore(Repositories, Context.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<System.Text.Json.JsonSerializerOptions>>(), new MemoryCache(new MemoryCacheOptions()));
        var settings = Context.Services.GetRequiredService<IProjectSettingsService>();
        var webBefore = await ReadPointAsync(webKey);

        await ShouldBeDeletedAsync(
            () => machinePolicies.SetAsync(organization, "web", new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate }, AccessCaller.System),
            ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(
            () => keyValuePolicies.SetAsync(organization, "web", KeyValuePolicyDefaults.Create() with { Version = 1 }, AccessCaller.System, TestContext.Current.CancellationToken),
            ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(
            () => settings.SetAsync(organization, "web", new ProjectSettings { DateFormat = "D MMM YYYY" }, ProjectSettingsCondition.None, KeyValueCaller.System(), TestContext.Current.CancellationToken),
            ErrorCodes.ProjectDeleted);
        (await ReadPointAsync(webKey)).Should().BeEquivalentTo(webBefore, "nothing was written");

        // the active project takes them, until its organization is deleted
        await machinePolicies.SetAsync(organization, "base", new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate }, AccessCaller.System);
        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var baseBefore = await ReadPointAsync(projectKey);

        await ShouldBeDeletedAsync(
            () => machinePolicies.SetAsync(organization, "base", new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey }, AccessCaller.System),
            ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(
            () => keyValuePolicies.SetAsync(organization, "base", KeyValuePolicyDefaults.Create() with { Version = 1 }, AccessCaller.System, TestContext.Current.CancellationToken),
            ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(
            () => settings.PatchAsync(organization, "base", new System.Text.Json.Nodes.JsonObject { ["DateFormat"] = "D MMM YYYY" }, ProjectSettingsCondition.None, KeyValueCaller.System(), TestContext.Current.CancellationToken),
            ErrorCodes.OrganizationDeleted);
        (await ReadPointAsync(projectKey)).Should().BeEquivalentTo(baseBefore, "nothing was written");
    }

    // A save of the policy that loses the ETag to a write of another part of the point is tried again; only a change of
    // the policy's version answers PolicyVersionMismatch, and a deletion in between refuses the next attempt.
    [Fact]
    public async Task KeyValuePolicySave_RetriesAPointChangedWithoutAPolicyChange()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var organization = projectKey.Split('.')[0];
        var storage = new InterceptedRepositoryProvider(Repositories);
        var store = new CosmosKeyValuePolicyStore(storage, Context.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<System.Text.Json.JsonSerializerOptions>>(), new MemoryCache(new MemoryCacheOptions()));
        var partitionKey = new PartitionKey(AccessPointEntity.Partition);
        var changed = false;

        // a description changes after the store read the point and before its batch
        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (!changed)
            {
                changed = true;
                var point = await ReadPointAsync(projectKey);
                await Core.ReplaceItemAsync(point with { Description = "changed meanwhile" }, point.Id, partitionKey);
            }

            return null;
        };

        var saved = await store.SetAsync(organization, "base", KeyValuePolicyDefaults.Create() with { Version = 1 }, AccessCaller.System, TestContext.Current.CancellationToken);

        saved.Version.Should().Be(1);
        storage.CoreInterceptor.Batches.Select(batch => batch.StatusCode).Should().Equal(HttpStatusCode.PreconditionFailed, HttpStatusCode.OK);
        var stored = await ReadPointAsync(projectKey);
        stored.KeyValues!.Version.Should().Be(1);
        stored.Description.Should().Be("changed meanwhile", "the other write is kept");

        // a change of the version itself is a mismatch
        storage.CoreInterceptor.Reset();
        changed = false;
        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (!changed)
            {
                changed = true;
                var point = await ReadPointAsync(projectKey);
                await Core.ReplaceItemAsync(point with { KeyValues = point.KeyValues! with { Version = 2 } }, point.Id, partitionKey);
            }

            return null;
        };

        var stale = () => store.SetAsync(organization, "base", KeyValuePolicyDefaults.Create() with { Version = 2 }, AccessCaller.System, TestContext.Current.CancellationToken);
        (await stale.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.PolicyVersionMismatch);

        // a deletion in between refuses the next attempt
        storage.CoreInterceptor.Reset();
        changed = false;
        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (!changed)
            {
                changed = true;
                await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
            }

            return null;
        };

        await ShouldBeDeletedAsync(
            () => store.SetAsync(organization, "base", KeyValuePolicyDefaults.Create() with { Version = 3 }, AccessCaller.System, TestContext.Current.CancellationToken),
            ErrorCodes.ProjectDeleted);
        (await ReadPointAsync(projectKey)).KeyValues!.Version.Should().Be(2);
    }

    [Fact]
    public async Task CatalogAndPolicyList_LeaveOutDeletedTargets()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var webKey = await CreateProjectAsync(organization, ownerId, "web");
        var (otherOwnerId, otherOrganization, otherKey) = await CreateOrganizationAsync();
        var otherWebKey = await CreateProjectAsync(otherOrganization, otherOwnerId, "web");

        foreach (var key in new[] { projectKey, webKey, otherKey, otherWebKey })
        {
            var point = await ReadPointAsync(key);
            await ReplacePointAsync(point with { KeyValues = KeyValuePolicyDefaults.Create() with { Version = 1 } });
        }

        var service = CreateService();
        await service.DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteAccessPointAsync(otherWebKey, AccessCaller.Account(otherOwnerId), TestContext.Current.CancellationToken);
        var catalog = Context.Services.GetRequiredService<CosmosOrganizationCatalog>();
        var store = new CosmosKeyValuePolicyStore(Repositories, Context.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<System.Text.Json.JsonSerializerOptions>>(), new MemoryCache(new MemoryCacheOptions()));

        var organizations = await catalog.ListAsync(TestContext.Current.CancellationToken);
        var policies = (await store.ListAsync(TestContext.Current.CancellationToken))
            .Select(entry => $"{entry.Organization}.{entry.Project}")
            .ToList();

        organizations.Should().Contain(otherOrganization).And.NotContain(organization);
        policies.Should().Contain(otherKey).And.NotContain([projectKey, webKey, otherWebKey]);
    }

    private static async Task ShouldBeDeletedAsync(Func<Task> action, string errorCode)
    {
        var refusal = (await action.Should().ThrowAsync<TargetDeletedException>()).Which;
        refusal.ErrorCode.Should().Be(errorCode);
        refusal.AsConflict.Should().BeFalse();
    }
}
