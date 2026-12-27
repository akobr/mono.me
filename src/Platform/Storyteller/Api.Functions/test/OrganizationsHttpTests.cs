using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class OrganizationsHttpTests
{
    private const string Commercial = """{ "Type": "Commercial" }""";

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    [Theory]
    [InlineData("acme")]
    [InlineData(" ACME ")]
    public async Task SetOrganizationType_PassesTheTypeTheNameAndTheCaller(string key)
    {
        var access = new RecordingAccess();

        var result = await Http(access).SetOrganizationType(TestRequests.User("PUT", Commercial), key);

        var point = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AccessPoint>();
        (point.Key, point.Type).ShouldBe(("acme", OrganizationTypes.Commercial));
        access.Changes.ShouldBe([("acme", OrganizationTypes.Commercial, TestRequests.UserId)]);
    }

    [Fact]
    public async Task SetOrganizationType_AProject_IsBadRequest()
    {
        var access = new RecordingAccess();

        var result = await Http(access).SetOrganizationType(TestRequests.User("PUT", Commercial), "acme.billing");

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe("Only an organization has a type: the key is the name of the organization.");
        access.Changes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "The type of the organization is missing.")]
    [InlineData("null", "The type of the organization is missing.")]
    [InlineData("{}", "The request body is not a type of an organization (at $).")]
    [InlineData("[1]", "The request body is not a type of an organization (at $).")]
    public async Task SetOrganizationType_MissingOrInvalidBody_IsBadRequest(string body, string message)
    {
        var access = new RecordingAccess();

        var result = await Http(access).SetOrganizationType(TestRequests.User("PUT", body), "acme");

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe(message);
        access.Changes.ShouldBeEmpty();
    }

    // An Administrator manages the members, not what the organization is. Debug builds (DEV_AUTH) skip the check.
    [Fact]
    public async Task SetOrganizationType_BelowOwner_IsAccessDenied()
    {
        var access = new RecordingAccess { Role = AccountRole.Administrator };

        if (DevAuth)
        {
            (await Http(access).SetOrganizationType(TestRequests.User("PUT", Commercial), "acme")).ShouldBeOfType<OkObjectResult>();
            return;
        }

        (await Should.ThrowAsync<AccessDeniedException>(() => Http(access).SetOrganizationType(TestRequests.User("PUT", Commercial), "acme")))
            .ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        access.Changes.ShouldBeEmpty();
    }

    // Also for an actor without a restriction, and in every build: an assistant never changes what the person signed for.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetOrganizationType_ThroughAnActor_IsActorRestricted(bool restricted)
    {
        var access = new RecordingAccess();
        IReadOnlyList<string> restrictions = restricted ? [ActorRestrictions.NoSecretReveal] : [];

        var exception = await Should.ThrowAsync<AccessDeniedException>(
            () => Http(access).SetOrganizationType(TestRequests.DelegatedUser(restrictions, "PUT", Commercial, TestRequests.ClientId), "acme"));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        access.Changes.ShouldBeEmpty();
    }

    [Fact]
    public async Task SetOrganizationType_Machine_IsRefusedInEveryBuild()
    {
        var access = new RecordingAccess();

        await UserOnlyRoutes.ShouldRefuseMachineAsync(
            () => Http(access).SetOrganizationType(UserOnlyRoutes.Machine("PUT", Commercial), "acme"),
            "Changing the type of an organization needs a user with the Owner role.");

        if (!DevAuth)
        {
            await Should.ThrowAsync<SecurityTokenException>(() => Http(access).SetOrganizationType(UserOnlyRoutes.NotActingForAUser("PUT", Commercial), "acme"));
        }

        access.Changes.ShouldBeEmpty();
    }

    private static OrganizationsHttp Http(IAccessService access) => new(access, FunctionTestDoubles.ApiJsonOptions);

    private sealed class RecordingAccess : IAccessService
    {
        public AccountRole Role { get; init; } = AccountRole.Owner;

        public List<(string Organization, string Type, string CallerId)> Changes { get; } = [];

        public Task<AccessPoint> SetOrganizationTypeAsync(string organization, string type, AccessCaller caller)
        {
            Changes.Add((organization, type, caller.Actor.Id));
            return Task.FromResult(new AccessPoint
            {
                Key = organization,
                Type = type,
                AccessMap = new Dictionary<string, AccountRole> { [caller.Actor.Id] = AccountRole.Owner },
            });
        }

        public Task<AccountRole> GetAccountRoleAsync(string accountId, string accessPointKey) => Task.FromResult(Role);

        public Task<Account?> GetAccountAsync(string id) => throw new NotSupportedException();

        public Task<Account> CreateAccountAsync(AccountCreate model, AccessCaller caller) => throw new NotSupportedException();

        public Task<IEnumerable<AccessPoint>> GetAccessPointsAsync(string accountId) => throw new NotSupportedException();

        public Task<AccessPoint?> GetAccessPointAsync(string key) => throw new NotSupportedException();

        public Task<AccessPoint> CreateAccessPointAsync(AccessPointCreate model, AccessCaller caller) => throw new NotSupportedException();

        public Task<bool> GrantPermissionAsync(Permission model, AccessCaller caller) => throw new NotSupportedException();

        public Task<bool> RevokePermissionAsync(Permission model, AccessCaller caller) => throw new NotSupportedException();

        public Task<IReadOnlyList<AccessPointMember>> GetMembersAsync(string accessPointKey, string actorId) => throw new NotSupportedException();

        public Task<AccessPointMember> SetMemberRoleAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller) => throw new NotSupportedException();

        public Task RemoveMemberAsync(string accessPointKey, string accountId, AccessCaller caller) => throw new NotSupportedException();

        public Task<AccountRole> JoinAccessPointAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller, string? detail = null) => throw new NotSupportedException();

        public Task<IEnumerable<MachineAccess>> GetMachineAccessesAsync(string organization, string project) => throw new NotSupportedException();

        public Task<MachineAccess?> GetMachineAccessAsync(string organization, string project, string id) => throw new NotSupportedException();

        public Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model, AccessCaller caller) => throw new NotSupportedException();

        public Task<MachineAccess> ResetMachineAccessAsync(string organization, string project, string appId, AccessCaller caller) => throw new NotSupportedException();

        public Task<bool> DeleteMachineAccessAsync(string organization, string project, string appId, AccessCaller caller) => throw new NotSupportedException();

        public Task<bool> VerifyAccessForMachineAsync(string organization, string project, string appId) => throw new NotSupportedException();
    }
}
