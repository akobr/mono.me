#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using FluentAssertions;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// An identity provider can take longer to create a registration than the settling time of a deletion: the project may be
// deleted, purged and even created again meanwhile. The machine is then not stored, and its registration goes.
public class MachineCreationDuringDeletionTests(Startup startup)
    : DeletionWorkerTestsBase(startup)
{
    [Fact]
    public async Task ProjectDeletedMeanwhile_RefusesTheMachine_AndRemovesItsRegistration()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        IdentityProvider.DuringCreate = () => CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);

        var create = () => CreateMachineAsync(organization, ownerId);

        (await create.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.ProjectDeleted);
        await ShouldHaveLeftNothingAsync(organization);
    }

    [Fact]
    public async Task ProjectPurgedMeanwhile_RefusesTheMachine_AndRemovesItsRegistration()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        IdentityProvider.DuringCreate = () => PurgeAsync(projectKey, ownerId);

        var create = () => CreateMachineAsync(organization, ownerId);

        (await create.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.ProjectDeleted);
        await ShouldHaveLeftNothingAsync(organization);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectGoneOrCreatedAgainMeanwhile_NeverGetsTheMachineOfItsPredecessor(bool isCreatedAgain)
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        IdentityProvider.DuringCreate = async () =>
        {
            await PurgeAsync(projectKey, ownerId);

            // the stub's time to live frees the name
            await DeletePointAsync(projectKey);

            if (isCreatedAgain)
            {
                await CreateProjectAsync(organization, ownerId, "base");
            }
        };

        var create = () => CreateMachineAsync(organization, ownerId);

        await create.Should().ThrowAsync<NotFoundException>();
        await ShouldHaveLeftNothingAsync(organization);
    }

    private async Task PurgeAsync(string projectKey, string ownerId)
    {
        var deletion = await CreateDeletions().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), Cancellation);
        PassTheWindow();
        (await RunAsync(CreateWorker(), [deletion.DeletionId])).Should().Be(1);
        var job = await ReadJobAsync(deletion.DeletionId);
        job.Status.Should().Be(DeletionStatus.Purged, job.LastError);
    }

    private Task<MachineAccess> CreateMachineAsync(string organization, string ownerId)
    {
        return CreateAccess().CreateMachineAccessAsync(
            new MachineAccessCreate
            {
                Organization = organization,
                Project = "base",
                Scopes = [MachineScope.AnnotationRead],
                CredentialKind = MachineCredentialKind.ClientCredentials,
            },
            AccessCaller.Account(ownerId));
    }

    // Neither the machine nor a record of it is stored, and the registration at the provider is deleted.
    private async Task ShouldHaveLeftNothingAsync(string organization)
    {
        (await ListItemsAsync(organization)).Where(item => item.PartitionKey == "base.access").Should().BeEmpty();
        var created = IdentityProvider.Calls.Should().ContainSingle(call => call.StartsWith("create:", StringComparison.Ordinal)).Which;
        IdentityProvider.Calls.Should().ContainSingle(call => call.StartsWith("delete:", StringComparison.Ordinal))
            .Which.Should().Be(created.Replace("create:", "delete:", StringComparison.Ordinal));
    }
}
