using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.Agreements;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

using AgreementDocument = _42.Platform.Storyteller.Api.V1.Models.AgreementDocument;
using CurrentAgreements = _42.Platform.Storyteller.Api.V1.Models.CurrentAgreements;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The agreements routes: GET v1/access/agreements and POST v1/access/account/agreements. The settings are the handler's
// own (AgreementsSettings): the versions 0.3 and 0.2, and the privacy policy.
public class AgreementsHttpTests
{
    private const string UserId = TestRequests.UserId;

    private const string OutdatedMessage = AgreementsSettings.OutdatedMessage;

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    // The current documents, before the account exists: no read of the service, and never kept by a cache.
    [Fact]
    public void GetAgreements_Configured_AnswersTheCurrentDocumentsWithoutAStoredCopy()
    {
        var access = new RecordingAccess();
        var http = Http(access);
        var request = WithHttpContext(TestRequests.User());

        var result = http.GetAgreements(request);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBe(new CurrentAgreements
        {
            CustomerLicense = new AgreementDocument { Version = AgreementsSettings.CustomerLicenseVersion, Url = AgreementsSettings.CustomerLicenseUrl },
            DataProcessing = new AgreementDocument { Version = AgreementsSettings.DataProcessingVersion, Url = AgreementsSettings.DataProcessingUrl },
            PrivacyPolicyUrl = AgreementsSettings.PrivacyPolicyUrl,
        });
        ConfigurationConditionalReadTests.Headers(request).CacheControl.ToString().ShouldBe("no-store");
        access.Calls.ShouldBeEmpty();
    }

    // The privacy policy is optional: without it, the answer names none.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void GetAgreements_WithoutAPrivacyPolicy_NamesNone(string? privacyPolicyUrl)
    {
        var options = AgreementsSettings.Options();
        options.PrivacyPolicyUrl = privacyPolicyUrl;
        var http = Http(new RecordingAccess(), AgreementsSettings.Monitor(options));

        var result = http.GetAgreements(TestRequests.User());

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<CurrentAgreements>().PrivacyPolicyUrl.ShouldBeNull();
    }

    [Fact]
    public void GetAgreements_WithTheDates_AnswersThemAsTheyAreSet()
    {
        var http = Http(new RecordingAccess(), AgreementsSettings.Monitor(AgreementsSettings.Options("2026-12-30", "2027-01-15")));

        var result = http.GetAgreements(TestRequests.User());

        var agreements = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<CurrentAgreements>();
        agreements.CustomerLicense.EffectiveFrom.ShouldBe("2026-12-30");
        agreements.DataProcessing.EffectiveFrom.ShouldBe("2027-01-15");
    }

    // A deployment that asks for no agreements: 404 without a body, also never kept, so a later version shows at once.
    [Fact]
    public void GetAgreements_NotConfigured_IsNotFoundWithoutAStoredCopy()
    {
        var access = new RecordingAccess();
        var request = WithHttpContext(TestRequests.User());

        new AgreementsHttp(access, FunctionTestDoubles.ApiJsonOptions).GetAgreements(request).ShouldBeOfType<NotFoundResult>();
        Http(access, AgreementsSettings.Monitor(new AgreementsOptions())).GetAgreements(TestRequests.User()).ShouldBeOfType<NotFoundResult>();

        ConfigurationConditionalReadTests.Headers(request).CacheControl.ToString().ShouldBe("no-store");
        access.Calls.ShouldBeEmpty();
    }

    // The settings are read per request: a new version answers the next request.
    [Fact]
    public void GetAgreements_ReadsTheSettingsPerRequest()
    {
        var settings = AgreementsSettings.Monitor();
        var http = Http(new RecordingAccess(), settings);

        http.GetAgreements(TestRequests.User()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<CurrentAgreements>().CustomerLicense.Version.ShouldBe("0.3");

        var next = AgreementsSettings.Options();
        next.CustomerLicenseVersion = "0.4";
        settings.CurrentValue = next;

        http.GetAgreements(TestRequests.User()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<CurrentAgreements>().CustomerLicense.Version.ShouldBe("0.4");
    }

    // Reading the agreements is harmless: a client that acts for the person may show them.
    [Fact]
    public void GetAgreements_ThroughAnActor_Answers()
    {
        var http = Http(new RecordingAccess());

        http.GetAgreements(TestRequests.DelegatedUser()).ShouldBeOfType<OkObjectResult>();
    }

    // The agreements are for people: a machine is refused in every build, before anything is read or written.
    [Fact]
    public async Task BothRoutes_Machine_IsAccessDeniedInEveryBuild()
    {
        var access = new RecordingAccess();
        var http = Http(access);

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Task.FromResult(http.GetAgreements(UserOnlyRoutes.Machine())));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.AcceptAgreements(UserOnlyRoutes.Machine("POST", AgreementsSettings.CurrentVersionsBody())));

        access.Calls.ShouldBeEmpty();
    }

    // A token that does not act for a user is 401 in Release builds; Debug builds (DEV_AUTH) skip that check.
    [Fact]
    public async Task BothRoutes_TokenThatDoesNotActForAUser_IsUnauthorizedInReleaseBuilds()
    {
        var access = new RecordingAccess();
        var http = Http(access);

        if (DevAuth)
        {
            http.GetAgreements(UserOnlyRoutes.NotActingForAUser()).ShouldBeOfType<OkObjectResult>();
            return;
        }

        Should.Throw<SecurityTokenException>(() => http.GetAgreements(UserOnlyRoutes.NotActingForAUser())).Message.ShouldBe(UserOnlyRoutes.NotActingForAUserMessage);
        (await Should.ThrowAsync<SecurityTokenException>(() => http.AcceptAgreements(UserOnlyRoutes.NotActingForAUser("POST", AgreementsSettings.CurrentVersionsBody()))))
            .Message.ShouldBe(UserOnlyRoutes.NotActingForAUserMessage);
        access.Calls.ShouldBeEmpty();
    }

    // The current versions are recorded for the caller's account, with the path SignIn and the configured dates, and the
    // account comes back with its acceptance. An account that accepted nothing yet (invited, seeded) is a business.
    [Theory]
    [InlineData(null, null)]
    [InlineData("2026-12-30", "2027-01-15")]
    public async Task AcceptAgreements_CurrentVersions_RecordsThemWithThePathSignIn(string? customerLicenseEffectiveFrom, string? dataProcessingEffectiveFrom)
    {
        var access = new RecordingAccess();
        var http = Http(access, AgreementsSettings.Monitor(AgreementsSettings.Options(customerLicenseEffectiveFrom, dataProcessingEffectiveFrom)));

        var result = await http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody()));

        var account = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Account>();
        account.Agreements.ShouldHaveSingleItem().Path.ShouldBe(AgreementAcceptancePaths.SignIn);
        access.Calls.ShouldBe([$"account:{UserId}", $"accept:{UserId}"]);
        access.Accepted.ShouldBe(new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            DataProcessingVersion = AgreementsSettings.DataProcessingVersion,
            Path = AgreementAcceptancePaths.SignIn,
            SignedUpAs = AgreementSignUps.Business,
            CustomerLicenseEffectiveFrom = customerLicenseEffectiveFrom is null ? null : DateOnly.Parse(customerLicenseEffectiveFrom, System.Globalization.CultureInfo.InvariantCulture),
            DataProcessingEffectiveFrom = dataProcessingEffectiveFrom is null ? null : DateOnly.Parse(dataProcessingEffectiveFrom, System.Globalization.CultureInfo.InvariantCulture),
        });
        access.Callers.ShouldHaveSingleItem().ShouldBeUserCaller();
    }

    // The account comes back as GET v1/access/account answers it: without its deleted targets.
    [Fact]
    public async Task AcceptAgreements_AnswersTheAccountWithoutItsDeletedTargets()
    {
        var access = new RecordingAccess
        {
            AccessMap = new Dictionary<string, AccountRole> { ["gone"] = AccountRole.Owner, ["gone.app"] = AccountRole.Owner, ["kept"] = AccountRole.Owner },
        };
        var deletions = new DeletedTargets().Organization("gone");

        var result = await Http(access).AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody(), deletions.Services()));

        var account = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Account>();
        account.AccessMap.ShouldBe(new Dictionary<string, AccountRole> { ["kept"] = AccountRole.Owner });
        account.Agreements.ShouldHaveSingleItem().Path.ShouldBe(AgreementAcceptancePaths.SignIn);
    }

    // Accepting again is the service's to tell (idempotent): the handler passes every request with current versions.
    [Fact]
    public async Task AcceptAgreements_Twice_PassesBothToTheService()
    {
        var access = new RecordingAccess();
        var http = Http(access);

        (await http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody()))).ShouldBeOfType<OkObjectResult>();
        (await http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody()))).ShouldBeOfType<OkObjectResult>();

        access.Calls.ShouldBe([$"account:{UserId}", $"accept:{UserId}", $"account:{UserId}", $"accept:{UserId}"]);
    }

    // Missing versions are outdated versions; a version is current only as written and in its own place. The message
    // names the current ones, and nothing is recorded.
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"CustomerLicenseVersion":"0.3"}""")]
    [InlineData("""{"DataProcessingVersion":"0.2"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.2","DataProcessingVersion":"0.3"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.30","DataProcessingVersion":"0.2"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.3 ","DataProcessingVersion":"0.2"}""")]
    [InlineData("""{"CustomerLicenseVersion":"0.1","DataProcessingVersion":"0.1"}""")]
    [InlineData("""{"CustomerLicenseVersion":null,"DataProcessingVersion":null}""")]
    public async Task AcceptAgreements_OutdatedOrMissingVersions_IsAgreementVersionsOutdated(string body)
    {
        var access = new RecordingAccess();
        var http = Http(access);

        var exception = await Should.ThrowAsync<ConflictException>(() => http.AcceptAgreements(TestRequests.User("POST", body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.AgreementVersionsOutdated);
        exception.Message.ShouldBe(OutdatedMessage);
        access.Calls.ShouldBe([$"account:{UserId}"]);
    }

    // The property names are read without regard to case, as every body of the API.
    [Fact]
    public async Task AcceptAgreements_CamelCaseNames_AreRead()
    {
        var access = new RecordingAccess();
        var http = Http(access);

        var result = await http.AcceptAgreements(TestRequests.User("POST", """{"customerLicenseVersion":"0.3","dataProcessingVersion":"0.2"}"""));

        result.ShouldBeOfType<OkObjectResult>();
        access.Calls.ShouldBe([$"account:{UserId}", $"accept:{UserId}"]);
    }

    [Theory]
    [InlineData("", "The acceptance of the agreements is missing.")]
    [InlineData("null", "The acceptance of the agreements is missing.")]
    [InlineData("[1, 2]", "The request body is not an acceptance of the agreements (at $).")]
    public async Task AcceptAgreements_MissingOrInvalidBody_IsBadRequestWithoutARecord(string body, string message)
    {
        var access = new RecordingAccess();
        var http = Http(access);

        var result = await http.AcceptAgreements(TestRequests.User("POST", body));

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        access.Calls.ShouldBeEmpty();
    }

    // A deployment that asks for no agreements has nothing to accept: 404 with an ErrorResponse, before the body is read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptAgreements_NotConfigured_IsNotFoundWithoutARecord(bool withMonitor)
    {
        var access = new RecordingAccess();
        var http = withMonitor
            ? Http(access, AgreementsSettings.Monitor(new AgreementsOptions()))
            : new AgreementsHttp(access, FunctionTestDoubles.ApiJsonOptions);

        var result = await http.AcceptAgreements(TestRequests.User("POST", "[1, 2]"));

        var error = result.ShouldBeOfType<NotFoundObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("This deployment asks for no agreements.");
        error.ErrorCode.ShouldBe(ErrorCodes.NotFound);
        access.Calls.ShouldBeEmpty();
    }

    // Only the person accepts: a client that acts for them is refused in every build, whatever its restrictions, before
    // the settings and the body. A ReadOnly actor never gets here (ActorRestrictionMiddleware).
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AcceptAgreements_ThroughAnActor_IsActorRestricted(bool configured, bool restricted)
    {
        var access = new RecordingAccess();
        var http = configured ? Http(access) : new AgreementsHttp(access, FunctionTestDoubles.ApiJsonOptions);
        string[] restrictions = restricted ? [ActorRestrictions.NoSecretReveal] : [];

        var exception = await Should.ThrowAsync<AccessDeniedException>(
            () => http.AcceptAgreements(TestRequests.DelegatedUser(restrictions, "POST", AgreementsSettings.CurrentVersionsBody(), TestRequests.ClientId)));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        exception.Message.ShouldBe("Only the person accepts the agreements, not a client that acts for them.");
        access.Calls.ShouldBeEmpty();
    }

    // The handler reads the account for its capacity: one that doesn't exist is 404 (the middleware answers
    // NotFoundException), and nothing is recorded.
    [Fact]
    public async Task AcceptAgreements_AccountThatDoesNotExist_IsNotFound()
    {
        var access = new RecordingAccess { AccountExists = false };
        var http = Http(access);

        var exception = await Should.ThrowAsync<NotFoundException>(() => http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody())));

        exception.Message.ShouldBe($"The account '{UserId}' doesn't exist.");
        access.Calls.ShouldBe([$"account:{UserId}"]);
    }

    // The capacity: the body's, else the account's own, else Business. A private person accepts the current CLA only, and
    // a DPA version they send is not recorded; AgeConfirmed is not read here.
    [Theory]
    [InlineData(AgreementSignUps.Consumer, false, """{"CustomerLicenseVersion":"0.3"}""")]
    [InlineData(AgreementSignUps.Consumer, false, """{"CustomerLicenseVersion":"0.3","SignedUpAs":"Consumer"}""")]
    [InlineData(AgreementSignUps.Consumer, false, """{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.1","AgeConfirmed":false}""")]
    [InlineData(AgreementSignUps.Business, true, """{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business"}""")]
    [InlineData(AgreementSignUps.Business, true, """{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","AgeConfirmed":false}""")]
    [InlineData(null, true, """{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business","AgeConfirmed":true}""")]
    public async Task AcceptAgreements_TheCapacity_IsTheBodysOrTheAccountsOrBusiness(string? accountSignedUpAs, bool business, string body)
    {
        var access = new RecordingAccess { SignedUpAs = accountSignedUpAs };
        var http = Http(access, AgreementsSettings.Monitor(AgreementsSettings.Options("2026-12-30", "2027-01-15")));

        var result = await http.AcceptAgreements(TestRequests.User("POST", body));

        result.ShouldBeOfType<OkObjectResult>();
        access.Accepted.ShouldBe(new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            DataProcessingVersion = business ? AgreementsSettings.DataProcessingVersion : null,
            Path = AgreementAcceptancePaths.SignIn,
            SignedUpAs = business ? AgreementSignUps.Business : AgreementSignUps.Consumer,
            CustomerLicenseEffectiveFrom = new DateOnly(2026, 12, 30),
            DataProcessingEffectiveFrom = business ? new DateOnly(2027, 1, 15) : null,
        });
        access.Calls.ShouldBe([$"account:{UserId}", $"accept:{UserId}"]);
    }

    // A private person who accepts as a business switches: both current versions, the path SwitchToBusiness.
    [Fact]
    public async Task AcceptAgreements_PrivatePersonAsABusiness_SwitchesToBusiness()
    {
        var access = new RecordingAccess { SignedUpAs = AgreementSignUps.Consumer };
        var http = Http(access);

        var result = await http.AcceptAgreements(TestRequests.User("POST", """{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.2","SignedUpAs":"Business"}"""));

        var account = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Account>();
        account.Agreements.ShouldHaveSingleItem().Path.ShouldBe(AgreementAcceptancePaths.SwitchToBusiness);
        account.SignedUpAs.ShouldBe(AgreementSignUps.Business);
        access.Accepted.ShouldBe(new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            DataProcessingVersion = AgreementsSettings.DataProcessingVersion,
            Path = AgreementAcceptancePaths.SwitchToBusiness,
            SignedUpAs = AgreementSignUps.Business,
        });
    }

    // The switch needs the DPA too; a private person's acceptance needs the current CLA. The message names what the
    // capacity needs, and nothing is recorded.
    [Theory]
    [InlineData("""{"CustomerLicenseVersion":"0.3","SignedUpAs":"Business"}""", OutdatedMessage)]
    [InlineData("""{"CustomerLicenseVersion":"0.3","DataProcessingVersion":"0.1","SignedUpAs":"Business"}""", OutdatedMessage)]
    [InlineData("""{"CustomerLicenseVersion":"0.1","DataProcessingVersion":"0.2"}""", AgreementsSettings.ConsumerOutdatedMessage)]
    [InlineData("{}", AgreementsSettings.ConsumerOutdatedMessage)]
    public async Task AcceptAgreements_PrivatePersonWithOutdatedVersions_IsAgreementVersionsOutdated(string body, string message)
    {
        var access = new RecordingAccess { SignedUpAs = AgreementSignUps.Consumer };
        var http = Http(access);

        var exception = await Should.ThrowAsync<ConflictException>(() => http.AcceptAgreements(TestRequests.User("POST", body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.AgreementVersionsOutdated);
        exception.Message.ShouldBe(message);
        access.Calls.ShouldBe([$"account:{UserId}"]);
    }

    // A business, or an account that accepted nothing yet, never becomes a private person here, whatever the versions:
    // the refusal comes before them, and the service is not called.
    [Theory]
    [InlineData(AgreementSignUps.Business, """{"CustomerLicenseVersion":"0.3","SignedUpAs":"Consumer"}""")]
    [InlineData(null, """{"CustomerLicenseVersion":"0.3","SignedUpAs":"Consumer"}""")]
    [InlineData(null, """{"CustomerLicenseVersion":"0.1","SignedUpAs":"Consumer","AgeConfirmed":true}""")]
    public async Task AcceptAgreements_PrivatePersonForABusiness_IsBusinessToConsumerRefused(string? accountSignedUpAs, string body)
    {
        var access = new RecordingAccess { SignedUpAs = accountSignedUpAs };
        var http = Http(access);

        var exception = await Should.ThrowAsync<ConflictException>(() => http.AcceptAgreements(TestRequests.User("POST", body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.BusinessToConsumerRefused);
        exception.Message.ShouldBe("A business account becomes a private person's only through the operator of the platform.");
        access.Calls.ShouldBe([$"account:{UserId}"]);
    }

    // A capacity is Business or Consumer as written; anything else is 400 SignUpIncomplete, before the versions.
    [Theory]
    [InlineData("business")]
    [InlineData("Private")]
    [InlineData("")]
    public async Task AcceptAgreements_AnUnknownCapacity_IsSignUpIncomplete(string signedUpAs)
    {
        var access = new RecordingAccess { SignedUpAs = AgreementSignUps.Consumer };
        var http = Http(access);
        var body = FunctionTestDoubles.ToJsonBody(new V1.Models.AgreementAcceptanceRequest { CustomerLicenseVersion = "0.1", SignedUpAs = signedUpAs });

        var exception = await Should.ThrowAsync<InvalidInputException>(() => http.AcceptAgreements(TestRequests.User("POST", body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.SignUpIncomplete);
        exception.Message.ShouldBe("SignedUpAs is Business or Consumer; leave it out to keep the account's own.");
        access.Calls.ShouldBe([$"account:{UserId}"]);
    }

    private static AgreementsHttp Http(RecordingAccess access, SettableOptionsMonitor<AgreementsOptions>? settings = null)
    {
        return new AgreementsHttp(access, FunctionTestDoubles.ApiJsonOptions, settings ?? AgreementsSettings.Monitor());
    }

    private static TestHttpRequestData WithHttpContext(TestHttpRequestData request)
    {
        return ConfigurationConditionalReadTests.WithHttpContext(request, ifNoneMatch: null);
    }

    // The access service of the handler: the acceptance it was given, and every call in order.
    private sealed class RecordingAccess : IAccessService
    {
        public List<string> Calls { get; } = [];

        public List<AccessCaller> Callers { get; } = [];

        public AgreementAcceptanceCreate? Accepted { get; private set; }

        public bool AccountExists { get; init; } = true;

        // The capacity of the caller's account: null when it accepted nothing yet.
        public string? SignedUpAs { get; init; }

        public IReadOnlyDictionary<string, AccountRole> AccessMap { get; init; } = new Dictionary<string, AccountRole>();

        public Task<Account> AcceptAgreementsAsync(string accountId, AgreementAcceptanceCreate acceptance, AccessCaller caller)
        {
            Calls.Add($"accept:{accountId}");
            Callers.Add(caller);

            if (!AccountExists)
            {
                throw new NotFoundException($"The account '{accountId}' doesn't exist.");
            }

            Accepted = acceptance;
            return Task.FromResult(new Account
            {
                Id = accountId,
                UserName = "ada@example.com",
                Name = "Ada",
                AccessMap = AccessMap,
                Agreements =
                [
                    new AgreementAcceptance
                    {
                        CustomerLicenseVersion = acceptance.CustomerLicenseVersion,
                        DataProcessingVersion = acceptance.DataProcessingVersion,
                        AcceptedAt = DateTimeOffset.UnixEpoch,
                        Path = acceptance.Path,
                        SignedUpAs = acceptance.SignedUpAs,
                    },
                ],
                SignedUpAs = acceptance.SignedUpAs,
            });
        }

        public Task<Account?> GetAccountAsync(string id)
        {
            Calls.Add($"account:{id}");
            return Task.FromResult(AccountExists
                ? new Account { Id = id, UserName = "ada@example.com", Name = "Ada", AccessMap = AccessMap, SignedUpAs = SignedUpAs }
                : null);
        }

        public Task<Account> CreateAccountAsync(AccountCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<AccountRole> JoinAccessPointAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller, string? detail = null) => throw new NotImplementedException();

        public Task<AccountRole> GetAccountRoleAsync(string accountId, string accessPointKey) => throw new NotImplementedException();

        public Task<IEnumerable<AccessPoint>> GetAccessPointsAsync(string accountId) => throw new NotImplementedException();

        public Task<AccessPoint?> GetAccessPointAsync(string key) => throw new NotImplementedException();

        public Task<AccessPoint> CreateAccessPointAsync(AccessPointCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> GrantPermissionAsync(Permission model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> RevokePermissionAsync(Permission model, AccessCaller caller) => throw new NotImplementedException();

        public Task<IReadOnlyList<AccessPointMember>> GetMembersAsync(string accessPointKey, string actorId) => throw new NotImplementedException();

        public Task<AccessPointMember> SetMemberRoleAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller) => throw new NotImplementedException();

        public Task RemoveMemberAsync(string accessPointKey, string accountId, AccessCaller caller) => throw new NotImplementedException();

        public Task<IEnumerable<MachineAccess>> GetMachineAccessesAsync(string organization, string project) => throw new NotImplementedException();

        public Task<MachineAccess?> GetMachineAccessAsync(string organization, string project, string id) => throw new NotImplementedException();

        public Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<MachineAccess> ResetMachineAccessAsync(string organization, string project, string appId, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> DeleteMachineAccessAsync(string organization, string project, string appId, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> VerifyAccessForMachineAsync(string organization, string project, string appId) => throw new NotImplementedException();
    }
}
