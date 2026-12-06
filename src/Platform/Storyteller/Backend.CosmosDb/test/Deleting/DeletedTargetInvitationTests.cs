using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests.Deleting;

// Invitations of a deleted target (spec 2026-12-06, section 6): its Administrators get the stamp after their role check,
// the invitee's list leaves them out, and the invitee, who is no member, gets an invitation that can't be accepted, with
// no word of the deletion.
public class DeletedTargetInvitationTests(Startup startup)
    : DeletionTestsBase(startup)
{
    private readonly RecordingSender _sender = new();

    private CosmosInvitationService Invitations => new(
        Repositories,
        Access,
        _sender,
        Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(),
        Options.Create(new InvitationOptions()),
        NullLogger<CosmosInvitationService>.Instance,
        Clock);

    [Fact]
    public async Task Administration_OfADeletedProject_IsProjectDeleted_AfterTheAdministratorCheck()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var readerId = await CreateBareAccountAsync();
        await GrantAsync(ownerId, readerId, projectKey, AccountRole.Reader);
        var pending = await Invitations.CreateInvitationAsync(projectKey, new InvitationCreate { Email = NewEmail(), Role = AccountRole.Reader }, ownerId, "Owner");
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        _sender.Sent.Clear();

        await ShouldBeDeletedAsync(() => Invitations.GetInvitationsAsync(projectKey, ownerId), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Invitations.CreateInvitationAsync(projectKey, new InvitationCreate { Email = NewEmail(), Role = AccountRole.Reader }, ownerId, "Owner"), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Invitations.ResendInvitationAsync(projectKey, pending.Id, ownerId), ErrorCodes.ProjectDeleted);
        await ShouldBeDeletedAsync(() => Invitations.RevokeInvitationAsync(projectKey, pending.Id, ownerId), ErrorCodes.ProjectDeleted);

        // a member without the role gets the refusal of an active project
        var list = () => Invitations.GetInvitationsAsync(projectKey, readerId);
        (await list.Should().ThrowAsync<AccessDeniedException>()).Which.Message.Should().NotContain("deleted");

        _sender.Sent.Should().BeEmpty("no email leaves for a deleted target");
        _sender.Revoked.Should().BeEmpty();
        (await ReadInvitationAsync(pending.Id)).Status.Should().Be(InvitationStatus.Pending, "the purge removes it, nothing else changes it");
    }

    [Fact]
    public async Task Administration_OfAProjectOfADeletedOrganization_IsOrganizationDeleted()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        await CreateService().DeleteAccessPointAsync(organization, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        await ShouldBeDeletedAsync(() => Invitations.GetInvitationsAsync(projectKey, ownerId), ErrorCodes.OrganizationDeleted);
        await ShouldBeDeletedAsync(() => Invitations.CreateInvitationAsync(organization, new InvitationCreate { Email = NewEmail(), Role = AccountRole.Reader }, ownerId, "Owner"), ErrorCodes.OrganizationDeleted);
    }

    [Fact]
    public async Task TheInvitee_OfADeletedTarget_NeitherSeesNorAcceptsNorDeclinesIt_AndLearnsNothingOfTheDeletion()
    {
        var (ownerId, organization, projectKey) = await CreateOrganizationAsync();
        var activeKey = await CreateProjectAsync(organization, ownerId, "active");
        var (otherOwnerId, otherOrganization, otherKey) = await CreateOrganizationAsync();
        var email = NewEmail();
        var toProject = await Invitations.CreateInvitationAsync(projectKey, new InvitationCreate { Email = email, Role = AccountRole.Reader }, ownerId, "Owner");
        var toActive = await Invitations.CreateInvitationAsync(activeKey, new InvitationCreate { Email = email, Role = AccountRole.Reader }, ownerId, "Owner");
        var toOtherOrganization = await Invitations.CreateInvitationAsync(otherKey, new InvitationCreate { Email = email, Role = AccountRole.Reader }, otherOwnerId, "Other");
        var service = CreateService();
        await service.DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);
        await service.DeleteAccessPointAsync(otherOrganization, AccessCaller.Account(otherOwnerId), TestContext.Current.CancellationToken);
        var invitee = new InvitationIdentity($"user_{Guid.NewGuid():N}", email, IsEmailVerified: true, UserName: email, Name: "Invitee");

        (await Invitations.GetPendingInvitationsAsync(email)).Select(invitation => invitation.Id).Should().Equal(toActive.Id);

        foreach (var id in new[] { toProject.Id, toOtherOrganization.Id })
        {
            var accept = () => Invitations.AcceptInvitationAsync(id, invitee);
            var decline = () => Invitations.DeclineInvitationAsync(id, invitee);

            var acceptRefusal = (await accept.Should().ThrowAsync<ConflictException>()).Which;
            acceptRefusal.Should().NotBeOfType<TargetDeletedException>();
            acceptRefusal.ErrorCode.Should().Be(ErrorCodes.InvitationNotPending);
            acceptRefusal.Message.Should().NotContain("deleted");
            (await decline.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.InvitationNotPending);
            (await ReadInvitationAsync(id)).Status.Should().Be(InvitationStatus.Pending);
        }

        (await Access.GetAccountAsync(invitee.AccountId)).Should().BeNull("no account is created for an invitation that can't be accepted");
        (await ReadPointAsync(projectKey)).AccessMap.Should().NotContainKey(invitee.AccountId);

        // the invitation to the active project is accepted as ever
        var account = await Invitations.AcceptInvitationAsync(toActive.Id, invitee);
        account.AccessMap.Should().Contain(activeKey, AccountRole.Reader);
    }

    // An acceptance whose join failed is completed by a later accept; not when the target was deleted meanwhile.
    [Fact]
    public async Task APendingJoin_OfADeletedTarget_IsNotCompleted()
    {
        var (ownerId, _, projectKey) = await CreateOrganizationAsync();
        var email = NewEmail();
        var invitation = await Invitations.CreateInvitationAsync(projectKey, new InvitationCreate { Email = email, Role = AccountRole.Reader }, ownerId, "Owner");
        var invitee = new InvitationIdentity($"user_{Guid.NewGuid():N}", email, IsEmailVerified: true, UserName: email, Name: "Invitee");
        var stored = await ReadInvitationAsync(invitation.Id);
        await Core.ReplaceItemAsync(
            stored with { Status = InvitationStatus.Accepted, AcceptedById = invitee.AccountId, RespondedAt = Clock.Now, IsJoinPending = true },
            stored.Id,
            new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition));
        await CreateService().DeleteAccessPointAsync(projectKey, AccessCaller.Account(ownerId), TestContext.Current.CancellationToken);

        var accept = () => Invitations.AcceptInvitationAsync(invitation.Id, invitee);

        (await accept.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.InvitationNotPending);
        (await ReadPointAsync(projectKey)).AccessMap.Should().NotContainKey(invitee.AccountId);
    }

    private static string NewEmail() => $"del-inv-{Guid.NewGuid():N}@example.com";

    private static async Task ShouldBeDeletedAsync(Func<Task> action, string errorCode)
    {
        (await action.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(errorCode);
    }

    private async Task<InvitationEntity> ReadInvitationAsync(string id)
    {
        return await Core.TryReadItemAsync(
            $"{InvitationEntity.IdPrefix}{id}",
            new Microsoft.Azure.Cosmos.PartitionKey(AccessPointEntity.Partition),
            stream => stream.DeserializeSystemTextJson<InvitationEntity>(SerializerOptions));
    }

    private sealed class RecordingSender : IInvitationSender
    {
        public List<string> Sent { get; } = [];

        public List<string> Revoked { get; } = [];

        public Task<string> SendAsync(Invitation invitation, CancellationToken cancellationToken = default)
        {
            var externalId = $"ext-{Guid.NewGuid():N}";
            Sent.Add(externalId);
            return Task.FromResult(externalId);
        }

        public Task RevokeAsync(string externalInvitationId, CancellationToken cancellationToken = default)
        {
            Revoked.Add(externalInvitationId);
            return Task.CompletedTask;
        }
    }
}
