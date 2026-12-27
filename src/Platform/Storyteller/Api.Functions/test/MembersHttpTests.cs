using System.Security.Claims;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.Agreements;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ApiAccountCreate = _42.Platform.Storyteller.Api.V1.Models.AccountCreate;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class MembersHttpTests
{
    private const string EntraAccountId = "8a7b6c5d-4e3f-4a1b-8c9d-0e1f2a3b4c5d:3f2c6a8e-6c1d-4a59-9a47-0a2f4f4c1b2d";

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    [Fact]
    public async Task SetMemberRole_UsesTheCallerAndANormalizedKey()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.SetMemberRole(UserRequest(FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = AccountRole.Reader })), " ACME.Billing ", "user-2");

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AccessPointMember>().Role.ShouldBe(AccountRole.Reader);
        access.Calls.ShouldBe(["set:acme.billing:user-2:Reader:user-1"]);
    }

    [Theory]
    [InlineData(AccountRole.None)]
    [InlineData((AccountRole)42)]
    public async Task SetMemberRole_InvalidRole_ReturnsBadRequest(AccountRole role)
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.SetMemberRole(UserRequest(FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = role })), "acme.billing", "user-2");

        result.ShouldBeOfType<BadRequestObjectResult>();
        access.Calls.ShouldBeEmpty();
    }

    // The worker's [FromBody] binding failed these bodies with a 500 before the handler ran. The role is required,
    // so {} is not a member role either.
    [Theory]
    [InlineData("", "A role other than None is required; remove the member instead.")]
    [InlineData("null", "A role other than None is required; remove the member instead.")]
    [InlineData("[1, 2]", "The request body is not a member role (at $).")]
    [InlineData("{}", "The request body is not a member role (at $).")]
    public async Task SetMemberRole_MissingOrInvalidBody_ReturnsBadRequestWithoutCallingTheService(string body, string message)
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.SetMemberRole(UserRequest(body), "acme.billing", "user-2");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        access.Calls.ShouldBeEmpty();
    }

    // The worker's [FromBody] binding refused a body without a content type; the handler reads it.
    [Fact]
    public async Task SetMemberRole_BodyWithoutAContentType_IsRead()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.SetMemberRole(UserRequest(FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = AccountRole.Contributor }), contentType: false), "acme.billing", "user-2");

        result.ShouldBeOfType<OkObjectResult>();
        access.Calls.ShouldBe(["set:acme.billing:user-2:Contributor:user-1"]);
    }

    [Fact]
    public async Task SetMemberRole_PropertyAndEnumNamesInAnyCase_AreRead()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.SetMemberRole(UserRequest("""{ "role": "administrator" }"""), "acme.billing", "user-2");

        result.ShouldBeOfType<OkObjectResult>();
        access.Calls.ShouldBe(["set:acme.billing:user-2:Administrator:user-1"]);
    }

    // An actor under NoSecretReveal may not give a member secret reads: a role from ContributorWithSecrets up is refused
    // in every build, before the service is asked; lower roles pass, and so does every role without the restriction.
    [Theory]
    [InlineData(AccountRole.ContributorWithSecrets)]
    [InlineData(AccountRole.Administrator)]
    [InlineData(AccountRole.Owner)]
    public async Task SetMemberRole_ARoleThatReadsSecrets_ThroughARestrictedActor_IsActorRestricted(AccountRole role)
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);
        var body = FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = role });

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.SetMemberRole(UserRequest(body, restricted: true), "acme.billing", "user-2"));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        access.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(AccountRole.Reader, true)]
    [InlineData(AccountRole.Contributor, true)]
    [InlineData(AccountRole.ContributorWithSecrets, false)]
    [InlineData(AccountRole.Owner, false)]
    public async Task SetMemberRole_ALowerRoleThroughARestrictedActor_OrAnyRoleWithoutIt_IsSet(AccountRole role, bool restricted)
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);
        var body = FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = role });

        var result = await http.SetMemberRole(UserRequest(body, restricted: restricted), "acme.billing", "user-2");

        result.ShouldBeOfType<OkObjectResult>();
        access.Calls.ShouldBe([$"set:acme.billing:user-2:{role}:user-1"]);
    }

    // Read as values ORed, 1 | 2 would be ContributorWithSecrets.
    [Fact]
    public async Task SetMemberRole_TwoRolesInOneName_IsABadRequest()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.SetMemberRole(UserRequest("""{"Role":"Reader, Contributor"}"""), "acme.billing", "user-2");

        result.ShouldBeOfType<BadRequestObjectResult>();
        access.Calls.ShouldBeEmpty();
    }

    // A role change and the removal of another member need a recent sign-in (Auth:StepUp), in every build, before the
    // service is asked; leaving (removing oneself) does not (424-264).
    [Fact]
    public async Task SetRoleAndRemoveOther_WithAStaleSignIn_RequireAStepUp_LeavingDoesNot()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);
        var body = FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = AccountRole.Reader });

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.SetMemberRole(UserRequest(body).WithSignIn(TestRequests.StaleSignIn), "acme.billing", "user-2"));
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.RemoveMember(UserRequest().WithSignIn(TestRequests.StaleSignIn), "acme.billing", "user-2"));
        access.Calls.ShouldBeEmpty();

        (await http.RemoveMember(UserRequest().WithSignIn(TestRequests.StaleSignIn), "acme.billing", "user-1")).ShouldBeOfType<NoContentResult>();
        access.Calls.ShouldBe(["remove:acme.billing:user-1:user-1"]);
    }

    // Debug builds (DEV_AUTH) serve a request without an identity as System: the removal reaches the service, which
    // decides with that caller, as before the step-up. Release builds refuse it (no User.Impersonation).
    [Fact]
    public async Task RemoveMember_WithoutAnIdentity_ReachesTheServiceInDebugBuilds()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);
        var services = FunctionTestDoubles.RequestServices;
        var (_, request) = FunctionTestDoubles.CreateRequest(services, method: "DELETE");

        if (!DevAuth)
        {
            await Should.ThrowAsync<Microsoft.IdentityModel.Tokens.SecurityTokenException>(() => http.RemoveMember(request, "acme.billing", "user-2"));
            access.Calls.ShouldBeEmpty();
            return;
        }

        (await http.RemoveMember(request, "acme.billing", "user-2")).ShouldBeOfType<NoContentResult>();
        access.Calls.ShouldBe(["remove:acme.billing:user-2:system"]);
    }

    [Fact]
    public async Task RemoveMember_ReturnsNoContent()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.RemoveMember(UserRequest(), "acme.billing", "user-1");

        result.ShouldBeOfType<NoContentResult>();
        access.Calls.ShouldBe(["remove:acme.billing:user-1:user-1"]);
    }

    // The access audit records who changed a membership: the account, through the actor that acted for it.
    [Fact]
    public async Task SetMemberRole_ThroughAnActor_PassesTheAccessCallerViaTheActor()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);
        var body = FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = AccountRole.Reader });

        (await http.SetMemberRole(TestRequests.DelegatedUser(method: "PUT", body: body), "acme.billing", "user-2")).ShouldBeOfType<OkObjectResult>();

        access.Callers.ShouldHaveSingleItem().ShouldBe(new AccessCaller(AuditActor.Account(TestRequests.UserId, "Ada") with { Via = TestRequests.ActorId })
        {
            CorrelationId = AccessCallerAssertions.InvocationId,
        });
    }

    [Fact]
    public async Task RemoveMember_PassesTheAccessCaller()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        await http.RemoveMember(UserRequest(), "acme.billing", "user-2");

        access.Callers.ShouldHaveSingleItem().ShouldBeUserCaller();
    }

    // Registration with a project creates its access points, so it is an access change of the caller.
    [Fact]
    public async Task PostAccount_PassesTheAccessCaller()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);

        await http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { Organization = "acme", Project = "billing" })));

        access.Callers.ShouldHaveSingleItem().ShouldBeUserCaller();
    }

    [Fact]
    public async Task GetMembers_PassesTheCaller()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.GetMembers(UserRequest(), "acme");

        result.ShouldBeOfType<OkObjectResult>();
        access.Calls.ShouldBe(["members:acme:user-1"]);
    }

    [Theory]
    [InlineData("acme", null)]
    [InlineData(null, "billing")]
    public async Task PostAccount_OnlyOneOfOrganizationAndProject_ReturnsBadRequest(string? organization, string? project)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);

        var result = await http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { Organization = organization, Project = project })));

        result.ShouldBeOfType<BadRequestObjectResult>();
        access.Calls.ShouldBe(["account:user-1"]);
    }

    [Fact]
    public async Task PostAccount_WithoutOrganizationAndProject_CreatesABareAccount()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);

        var result = await http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate())));

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull();
        access.Created.Organization.ShouldBeNull();
        access.Created.Project.ShouldBeNull();
        access.Created.UserName.ShouldBe("ada@example.com");
    }

    // The service trims the description and puts it on the project only; the handler passes it as sent.
    [Fact]
    public async Task PostAccount_WithAProjectDescription_PassesIt()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { Organization = "acme", Project = "billing", ProjectDescription = " Billing of Acme. " });

        var result = await http.PostAccount(UserRequest(body));

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull();
        access.Created.Organization.ShouldBe("acme");
        access.Created.Project.ShouldBe("billing");
        access.Created.ProjectDescription.ShouldBe(" Billing of Acme. ");
    }

    // The service decides the type; the handler passes what was sent, and nothing when nothing was.
    [Theory]
    [InlineData(null)]
    [InlineData("Personal")]
    [InlineData("Private")]
    public async Task PostAccount_WithAnOrganizationType_PassesIt(string? type)
    {
        var access = new RecordingAccess();
        var body = FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { Organization = "acme", Project = "billing", OrganizationType = type });

        (await AccountHttp(access).PostAccount(UserRequest(body))).ShouldBeOfType<OkObjectResult>();

        access.Created.ShouldNotBeNull().OrganizationType.ShouldBe(type);
    }

    [Fact]
    public async Task PostAccount_OrganizationTypeWithoutAnOrganization_ReturnsBadRequest()
    {
        var access = new RecordingAccess();

        var result = await AccountHttp(access).PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { OrganizationType = "Personal" })));

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe("The type of an organization needs an organization and a project.");
        access.Created.ShouldBeNull();
    }

    // The description belongs to the project the account creates; without one, it has nowhere to go.
    [Fact]
    public async Task PostAccount_ProjectDescriptionWithoutOrganizationAndProject_ReturnsBadRequest()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);

        var result = await http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { ProjectDescription = "Billing of Acme." })));

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("A project description needs an organization and a project.");
        access.Calls.ShouldBe(["account:user-1"]);
        access.Created.ShouldBeNull();
    }

    // A blank description is no description, so the bare account is created.
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task PostAccount_BlankProjectDescriptionWithoutOrganizationAndProject_CreatesABareAccount(string description)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);

        var result = await http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate { ProjectDescription = description })));

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull();
        access.Created.Project.ShouldBeNull();
    }

    // The worker's [FromBody] binding failed these bodies with a 500 before the handler ran. An account without
    // memberships is created with {}, not without a body.
    [Theory]
    [InlineData("", "The account is missing.")]
    [InlineData("null", "The account is missing.")]
    [InlineData("[1, 2]", "The request body is not an account (at $).")]
    public async Task PostAccount_MissingOrInvalidBody_ReturnsBadRequestWithoutCreatingAnAccount(string body, string message)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access);

        var result = await http.PostAccount(UserRequest(body));

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        access.Calls.ShouldBe(["account:user-1"]);
        access.Created.ShouldBeNull();
    }

    // The Entra ID modules write sub as {tid}:{oid}, the id the account is created under.
    [Fact]
    public async Task PostAccount_EntraId_CreatesTheAccountUnderTheTenantAndObjectId()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, IdentityProviderKind.EntraId);

        var result = await http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate()), userId: EntraAccountId));

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull().IdentityId.ShouldBe(EntraAccountId);
    }

    // Any other id under Entra ID means a token passed without the rewrite: a programming error, before any lookup.
    // Without the options, the provider is Entra ID, the default of Auth:Provider.
    [Theory]
    [InlineData("user-1", true)]
    [InlineData("user-1", false)]
    [InlineData("8A7B6C5D-4E3F-4A1B-8C9D-0E1F2A3B4C5D:3F2C6A8E-6C1D-4A59-9A47-0A2F4F4C1B2D", true)]
    [InlineData("8a7b6c5d-4e3f-4a1b-8c9d-0e1f2a3b4c5d", true)]
    public async Task PostAccount_EntraIdWithAnotherId_IsAProgrammingError(string userId, bool withOptions)
    {
        var access = new RecordingAccess();
        var http = withOptions
            ? AccountHttp(access, IdentityProviderKind.EntraId)
            : new AccessHttp(access, FunctionTestDoubles.ApiJsonOptions, NullLogger<AccessHttp>.Instance);

        await Should.ThrowAsync<InvalidOperationException>(() => http.PostAccount(UserRequest(FunctionTestDoubles.ToJsonBody(new ApiAccountCreate()), userId: userId)));

        access.Calls.ShouldBeEmpty();
        access.Created.ShouldBeNull();
    }

    // Creating the account accepts the agreements of a deployment that asks for them: the current versions go to the
    // service with the path Organization, the capacity, the age and the configured dates, with an organization or
    // without one.
    [Theory]
    [InlineData("acme", "billing", null)]
    [InlineData(null, null, null)]
    [InlineData("acme", "billing", "2026-12-30")]
    public async Task PostAccount_WithAgreements_PassesTheCurrentVersionsWithThePathOrganization(string? organization, string? project, string? effectiveFrom)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor(AgreementsSettings.Options(effectiveFrom, effectiveFrom)));
        var body = FunctionTestDoubles.ToJsonBody(new ApiAccountCreate
        {
            Organization = organization,
            Project = project,
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            DataProcessingVersion = AgreementsSettings.DataProcessingVersion,
            SignedUpAs = AgreementSignUps.Business,
            AgeConfirmed = true,
        });

        var result = await http.PostAccount(UserRequest(body));

        result.ShouldBeOfType<OkObjectResult>();
        var created = access.Created.ShouldNotBeNull();
        created.Organization.ShouldBe(organization);
        created.Agreement.ShouldBe(new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            DataProcessingVersion = AgreementsSettings.DataProcessingVersion,
            Path = AgreementAcceptancePaths.Organization,
            SignedUpAs = AgreementSignUps.Business,
            AgeConfirmed = true,
            CustomerLicenseEffectiveFrom = effectiveFrom is null ? null : new DateOnly(2026, 12, 30),
            DataProcessingEffectiveFrom = effectiveFrom is null ? null : new DateOnly(2026, 12, 30),
        });
        access.Calls.ShouldBe(["account:user-1", "create:user-1"]);
    }

    // {} with the answer and the current versions is a bare account that accepted them.
    [Fact]
    public async Task PostAccount_WithAgreements_EmptyBodyWithTheCurrentVersions_CreatesABareAccount()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor());

        var result = await http.PostAccount(UserRequest("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business","AgeConfirmed":true}"""));

        result.ShouldBeOfType<OkObjectResult>();
        var created = access.Created.ShouldNotBeNull();
        created.Organization.ShouldBeNull();
        created.Project.ShouldBeNull();
        created.Agreement.ShouldNotBeNull().Path.ShouldBe(AgreementAcceptancePaths.Organization);
    }

    // A private person accepts the current CLA only: a DPA version they send, current or not, is not recorded, nor the
    // date of the DPA.
    [Theory]
    [InlineData("""{"Organization":"acme","Project":"billing","CustomerLicenseVersion":"0.3","SignedUpAs":"Consumer","AgeConfirmed":true}""")]
    [InlineData("""{"Organization":"acme","Project":"billing","CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Consumer","AgeConfirmed":true}""")]
    [InlineData("""{"Organization":"acme","Project":"billing","CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.1","SignedUpAs":"Consumer","AgeConfirmed":true}""")]
    public async Task PostAccount_WithAgreements_PrivatePerson_RecordsTheCustomerLicenseOnly(string body)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor(AgreementsSettings.Options("2026-12-30", "2027-01-15")));

        var result = await http.PostAccount(UserRequest(body));

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull().Agreement.ShouldBe(new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            Path = AgreementAcceptancePaths.Organization,
            SignedUpAs = AgreementSignUps.Consumer,
            AgeConfirmed = true,
            CustomerLicenseEffectiveFrom = new DateOnly(2026, 12, 30),
        });
    }

    // Missing versions are outdated versions: a client that answered but sends no current versions gets 409 with the
    // current versions the answer needs in the message, and nothing is created.
    [Theory]
    [InlineData("""{"SignedUpAs":"Business","AgeConfirmed":true}""", AgreementsSettings.OutdatedMessage)]
    [InlineData("""{"Organization":"acme","Project":"billing","SignedUpAs":"Business","AgeConfirmed":true}""", AgreementsSettings.OutdatedMessage)]
    [InlineData("""{"Organization":"acme","Project":"billing","CustomerLicenseVersion":"0.3","SignedUpAs":"Business","AgeConfirmed":true}""", AgreementsSettings.OutdatedMessage)]
    [InlineData("""{"CustomerLicenseVersion":"0.1","DataProcessingVersion":"0.1","SignedUpAs":"Business","AgeConfirmed":true}""", AgreementsSettings.OutdatedMessage)]
    [InlineData("""{"CustomerLicenseVersion":"0.2","DataProcessingVersion":"0.3","SignedUpAs":"Business","AgeConfirmed":true}""", AgreementsSettings.OutdatedMessage)]
    [InlineData("""{"SignedUpAs":"Consumer","AgeConfirmed":true}""", AgreementsSettings.ConsumerOutdatedMessage)]
    [InlineData("""{"CustomerLicenseVersion":"0.2","DataProcessingVersion":"0.2","SignedUpAs":"Consumer","AgeConfirmed":true}""", AgreementsSettings.ConsumerOutdatedMessage)]
    public async Task PostAccount_WithAgreements_MissingOrOutdatedVersions_IsAgreementVersionsOutdatedWithoutACreate(string body, string message)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor());

        var exception = await Should.ThrowAsync<ConflictException>(() => http.PostAccount(UserRequest(body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.AgreementVersionsOutdated);
        exception.Message.ShouldBe(message);
        access.Calls.ShouldBe(["account:user-1"]);
        access.Created.ShouldBeNull();
    }

    // The answer and the age come before the versions: an older client that sends only the versions (sform, a cached
    // admin UI) gets the reason it can act on. A missing or unknown answer, a missing or false age: 400 SignUpIncomplete,
    // and nothing is created.
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Organization":"acme","Project":"billing"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.1","DataProcessingVersion":"0.1","AgeConfirmed":true}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business","AgeConfirmed":false}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business","AgeConfirmed":null}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","SignedUpAs":"Consumer","AgeConfirmed":false}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"business","AgeConfirmed":true}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Private","AgeConfirmed":true}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"","AgeConfirmed":true}""")]
    public async Task PostAccount_WithAgreements_MissingAnswerOrAge_IsSignUpIncompleteBeforeTheVersions(string body)
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor());

        var exception = await Should.ThrowAsync<InvalidInputException>(() => http.PostAccount(UserRequest(body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.SignUpIncomplete);
        exception.Message.ShouldBe(AgreementsSettings.SignUpIncompleteMessage);
        access.Calls.ShouldBe(["account:user-1"]);
        access.Created.ShouldBeNull();
    }

    // The checks of the body come first, and an existing account still gets its 400 without a body before any of them.
    [Fact]
    public async Task PostAccount_WithAgreements_KeepsTheOrderOfTheChecks()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor());

        var invalid = await http.PostAccount(UserRequest("""{"Organization":"acme"}"""));
        invalid.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe("The organization and the project are given together, or not at all.");

        var existing = new RecordingAccess { Existing = true };
        var existingResult = await AccountHttp(existing, agreements: AgreementsSettings.Monitor()).PostAccount(UserRequest("{}"));
        existingResult.ShouldBeOfType<BadRequestResult>();
        existing.Created.ShouldBeNull();
    }

    // The checks come before the names are read: an outdated client learns what to send, not a 401.
    [Fact]
    public async Task PostAccount_WithAgreements_OutdatedVersionsAndATokenWithoutNames_IsAgreementVersionsOutdated()
    {
        var access = new RecordingAccess();
        var http = AccountHttp(access, agreements: AgreementsSettings.Monitor());
        var request = UserRequest("""{"SignedUpAs":"Business","AgeConfirmed":true}""");
        request.FunctionContext.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim> { new("sub", "user-1"), new("scp", Scopes.User.Impersonation) };

        (await Should.ThrowAsync<ConflictException>(() => http.PostAccount(request))).ErrorCode.ShouldBe(ErrorCodes.AgreementVersionsOutdated);
        access.Created.ShouldBeNull();

        var unanswered = UserRequest("{}");
        unanswered.FunctionContext.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim> { new("sub", "user-1"), new("scp", Scopes.User.Impersonation) };
        (await Should.ThrowAsync<InvalidInputException>(() => http.PostAccount(unanswered))).ErrorCode.ShouldBe(ErrorCodes.SignUpIncomplete);
        access.Created.ShouldBeNull();
    }

    // A deployment that asks for no agreements creates as before and records nothing, whatever is sent.
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2"}""")]
    [InlineData("""{"CustomerLicenseVersion":"anything"}""")]
    [InlineData("""{"SignedUpAs":"Private","AgeConfirmed":false}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3","SignedUpAs":"Consumer","AgeConfirmed":true}""")]
    public async Task PostAccount_WithoutAgreements_CreatesWithoutAnAcceptance(string body)
    {
        var withoutMonitor = new RecordingAccess();
        var withEmptySettings = new RecordingAccess();

        (await AccountHttp(withoutMonitor).PostAccount(UserRequest(body))).ShouldBeOfType<OkObjectResult>();
        (await AccountHttp(withEmptySettings, agreements: AgreementsSettings.Monitor(new AgreementsOptions())).PostAccount(UserRequest(body))).ShouldBeOfType<OkObjectResult>();

        withoutMonitor.Created.ShouldNotBeNull().Agreement.ShouldBeNull();
        withEmptySettings.Created.ShouldNotBeNull().Agreement.ShouldBeNull();
    }

    // Members are managed by users (spec 7.4): a machine is refused in every build, also one whose credentials carry
    // every scope and User.Impersonation, before the service is asked.
    [Fact]
    public async Task MemberRoutes_Machine_IsAccessDeniedInEveryBuild()
    {
        var access = new RecordingAccess();
        var http = new MembersHttp(access, FunctionTestDoubles.ApiJsonOptions);
        var body = FunctionTestDoubles.ToJsonBody(new MemberRoleUpdate { Role = AccountRole.Owner });

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.GetMembers(UserOnlyRoutes.Machine(), "acme"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.SetMemberRole(UserOnlyRoutes.Machine("PUT", body), "acme.billing", "user-2"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.RemoveMember(UserOnlyRoutes.Machine("DELETE"), "acme.billing", "user-2"));

        access.Calls.ShouldBeEmpty();
    }

    // The handler of account registration under the provider; AuthKit keys accounts by the sub as it is.
    // With agreements, the deployment asks for them (section Legal).
    private static AccessHttp AccountHttp(RecordingAccess access, IdentityProviderKind provider = IdentityProviderKind.AuthKit, IOptionsMonitor<AgreementsOptions>? agreements = null)
    {
        return new AccessHttp(
            access,
            FunctionTestDoubles.ApiJsonOptions,
            NullLogger<AccessHttp>.Instance,
            authOptions: Options.Create(new UserAuthenticationOptions { Provider = provider }),
            agreementsOptions: agreements);
    }

    // A user's request; a body goes as JSON, with its content type unless contentType is false. Restricted makes it a
    // call through an actor under NoSecretReveal.
    private static TestHttpRequestData UserRequest(string? body = null, bool contentType = true, string userId = "user-1", bool restricted = false)
    {
        var services = FunctionTestDoubles.RequestServices;
        var headers = body is not null && contentType ? FunctionTestDoubles.JsonContentType() : null;
        var (context, request) = FunctionTestDoubles.CreateRequest(services, headers, body: body);
        context.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim>
        {
            new("sub", userId),
            new("preferred_username", "ada@example.com"),
            new("name", "Ada"),
            new("scp", Scopes.User.Impersonation),
        };
        context.Items[FunctionContextItemKeys.SignInRecency] = TestRequests.RecentSignIn;

        if (restricted)
        {
            context.Items[FunctionContextItemKeys.DelegatedActor] = "mcp";
            context.Items[FunctionContextItemKeys.DelegatedRestrictions] = new[] { ActorRestrictions.NoSecretReveal };
        }

        return request;
    }

    private sealed class RecordingAccess : IAccessService
    {
        public List<string> Calls { get; } = [];

        // The caller of every write, in order.
        public List<AccessCaller> Callers { get; } = [];

        public AccountCreate? Created { get; private set; }

        // The caller has an account already.
        public bool Existing { get; init; }

        public Task<IReadOnlyList<AccessPointMember>> GetMembersAsync(string accessPointKey, string actorId)
        {
            Calls.Add($"members:{accessPointKey}:{actorId}");
            return Task.FromResult<IReadOnlyList<AccessPointMember>>([]);
        }

        public Task<AccessPointMember> SetMemberRoleAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller)
        {
            Calls.Add($"set:{accessPointKey}:{accountId}:{role}:{caller.Actor.Id}");
            Callers.Add(caller);
            return Task.FromResult(new AccessPointMember { AccountId = accountId, Role = role });
        }

        public Task RemoveMemberAsync(string accessPointKey, string accountId, AccessCaller caller)
        {
            Calls.Add($"remove:{accessPointKey}:{accountId}:{caller.Actor.Id}");
            Callers.Add(caller);
            return Task.CompletedTask;
        }

        public Task<Account?> GetAccountAsync(string id)
        {
            Calls.Add($"account:{id}");
            return Task.FromResult(Existing ? new Account { Id = id, UserName = "ada@example.com", Name = "Ada", AccessMap = new Dictionary<string, AccountRole>() } : null);
        }

        public Task<Account> CreateAccountAsync(AccountCreate model, AccessCaller caller)
        {
            Calls.Add($"create:{model.IdentityId}");
            Created = model;
            Callers.Add(caller);
            return Task.FromResult(new Account
            {
                Id = model.IdentityId,
                UserName = model.UserName,
                Name = model.Name,
                AccessMap = new Dictionary<string, AccountRole>(),
            });
        }

        public Task<AccountRole> JoinAccessPointAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller, string? detail = null) => throw new NotImplementedException();

        public Task<AccountRole> GetAccountRoleAsync(string accountId, string accessPointKey) => throw new NotImplementedException();

        public Task<IEnumerable<AccessPoint>> GetAccessPointsAsync(string accountId) => throw new NotImplementedException();

        public Task<AccessPoint?> GetAccessPointAsync(string key) => throw new NotImplementedException();

        public Task<AccessPoint> CreateAccessPointAsync(AccessPointCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> GrantPermissionAsync(Permission model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> RevokePermissionAsync(Permission model, AccessCaller caller) => throw new NotImplementedException();

        public Task<IEnumerable<MachineAccess>> GetMachineAccessesAsync(string organization, string project) => throw new NotImplementedException();

        public Task<MachineAccess?> GetMachineAccessAsync(string organization, string project, string id) => throw new NotImplementedException();

        public Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<MachineAccess> ResetMachineAccessAsync(string organization, string project, string appId, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> DeleteMachineAccessAsync(string organization, string project, string appId, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> VerifyAccessForMachineAsync(string organization, string project, string appId) => throw new NotImplementedException();
    }
}
