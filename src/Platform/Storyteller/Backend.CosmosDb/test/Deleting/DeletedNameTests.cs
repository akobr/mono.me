using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// Creating access points next to deletions (spec 2026-12-06, sections 6 and 8): new points get their creation time and
// a project its instance; a deleted name tells only its Owners that it is deleted, and a stub's name is not free yet.
public class DeletedNameTests(Startup startup)
    : DeletionTestsBase(startup)
{
    [Fact]
    public async Task NewPoints_GetTheTimeOfTheirCreationRecord_AndAProjectItsInstance()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var otherKey = await CreateProjectAsync(organization, ownerId);

        var organizationPoint = await ReadPointAsync(organization);
        var projectPoint = await ReadPointAsync(projectKey);
        var otherPoint = await ReadPointAsync(otherKey);
        var organizationRecords = await ReadRecordsAsync(organization);
        var projectRecords = await ReadRecordsAsync(projectKey);

        organizationPoint.CreatedAt.Should().Be(organizationRecords[0].ToEntry().Time);
        organizationPoint.Instance.Should().BeNull("an organization has no keys of its own");
        projectPoint.CreatedAt.Should().Be(projectRecords[0].ToEntry().Time);
        projectPoint.Instance.Should().MatchRegex("^[0-9a-f]{12}$");
        otherPoint.Instance.Should().MatchRegex("^[0-9a-f]{12}$").And.NotBe(projectPoint.Instance);
        projectRecords[0].Action.Should().Be(AccessAuditAction.AccessPointCreated);
    }

    [Fact]
    public async Task ANewProjectInADeletedOrganization_IsOrganizationDeletedForItsOwner()
    {
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        await CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var create = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = organization, Project = "new", OwnerId = ownerId },
            AccessCaller.Account(ownerId));

        var refusal = (await create.Should().ThrowAsync<TargetDeletedException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.OrganizationDeleted);
        refusal.AsConflict.Should().BeFalse();
        (await ReadPointAsync($"{organization}.new")).Should().BeNull();
    }

    [Fact]
    public async Task ADeletedOrganizationsName_ForANonMember_IsTheRefusalOfAnyTakenOrganization()
    {
        // the same answer as for an active organization: a stranger never learns that it is deleted
        var (ownerId, organization, _) = await CreateOrganizationAsync();
        var (_, activeOrganization, _) = await CreateOrganizationAsync();
        var strangerId = await CreateBareAccountAsync();
        await CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var deleted = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = organization, Project = "mine", OwnerId = strangerId },
            AccessCaller.Account(strangerId));
        var active = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = activeOrganization, Project = "mine", OwnerId = strangerId },
            AccessCaller.Account(strangerId));

        var ofDeleted = (await deleted.Should().ThrowAsync<StorytellerException>()).Which;
        var ofActive = (await active.Should().ThrowAsync<StorytellerException>()).Which;
        ofDeleted.Should().NotBeOfType<TargetDeletedException>();
        ofDeleted.GetType().Should().Be(ofActive.GetType());
        ofDeleted.ErrorCode.Should().Be(ofActive.ErrorCode);
        ofDeleted.Message.Should().NotContain("deleted");
    }

    [Fact]
    public async Task ADeletedProjectsName_IsProjectDeletedAsAConflict_ForTheOrganizationsOwner()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var create = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = organization, Project = "base", OwnerId = ownerId },
            AccessCaller.Account(ownerId));

        var refusal = (await create.Should().ThrowAsync<TargetDeletedException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.ProjectDeleted);
        refusal.AsConflict.Should().BeTrue();
    }

    [Fact]
    public async Task AStubsName_IsNotFreeYet_ForEveryone()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var point = await ReadPointAsync(projectKey);

        // the stub the purge leaves: the stamp with PurgedAt, no members, and a ttl
        await ReplacePointAsync(new AccessPointEntity
        {
            Key = projectKey,
            AccessMap = new(),
            Deletion = point.Deletion! with { PurgedAt = Clock.Now },
            CreatedAt = point.CreatedAt,
            Instance = point.Instance,
            TimeToLiveInSeconds = 3600,
        });

        var create = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = organization, Project = "base", OwnerId = ownerId },
            AccessCaller.Account(ownerId));
        var restore = () => CreateService().RestoreAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var refusal = (await create.Should().ThrowAsync<ConflictException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.AccessPointExists);
        refusal.Message.Should().Contain("not free yet");
        await restore.Should().ThrowAsync<NotFoundException>("a purged target is gone");
    }

    [Fact]
    public async Task ADottedOrganizationName_IsInvalid_EvenWhenItNamesTheStubOfAPurgedProject()
    {
        // the name of a project's stub ("acme.web") is no organization: a stranger gets 400 InvalidName, as for any
        // dotted name, and never the stub's 409, which would tell that the project was purged just now
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        var point = await ReadPointAsync(projectKey);
        await ReplacePointAsync(new AccessPointEntity
        {
            Key = projectKey,
            AccessMap = new(),
            Deletion = point.Deletion! with { PurgedAt = Clock.Now },
            CreatedAt = point.CreatedAt,
            Instance = point.Instance,
            TimeToLiveInSeconds = 3600,
        });
        var strangerId = await CreateBareAccountAsync();

        var create = () => Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = projectKey, Project = "mine", OwnerId = strangerId },
            AccessCaller.Account(strangerId));

        var refusal = (await create.Should().ThrowAsync<InvalidInputException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.InvalidName);
        refusal.Message.Should().Contain("organization name").And.NotContain("not free yet");
    }
}
