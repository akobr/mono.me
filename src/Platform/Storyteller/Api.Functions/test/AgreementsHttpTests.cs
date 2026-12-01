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
// own (AgreementsSettings): the versions 0.3 and 0.2.
public class AgreementsHttpTests
{
    private const string UserId = TestRequests.UserId;

    private const string OutdatedMessage = "The agreements changed, or the request did not name them. The current ones are the Customer License Agreement 0.3 and the Data Processing Agreement 0.2: review them (GET v1/access/agreements) and send their versions.";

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
        });
        ConfigurationConditionalReadTests.Headers(request).CacheControl.ToString().ShouldBe("no-store");
        access.Calls.ShouldBeEmpty();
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
    // account comes back with its acceptance.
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
        access.Calls.ShouldBe([$"accept:{UserId}"]);
        access.Accepted.ShouldBe(new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = AgreementsSettings.CustomerLicenseVersion,
            DataProcessingVersion = AgreementsSettings.DataProcessingVersion,
            Path = AgreementAcceptancePaths.SignIn,
            CustomerLicenseEffectiveFrom = customerLicenseEffectiveFrom is null ? null : DateOnly.Parse(customerLicenseEffectiveFrom, System.Globalization.CultureInfo.InvariantCulture),
            DataProcessingEffectiveFrom = dataProcessingEffectiveFrom is null ? null : DateOnly.Parse(dataProcessingEffectiveFrom, System.Globalization.CultureInfo.InvariantCulture),
        });
        access.Callers.ShouldHaveSingleItem().ShouldBeUserCaller();
    }

    // Accepting again is the service's to tell (idempotent): the handler passes every request with current versions.
    [Fact]
    public async Task AcceptAgreements_Twice_PassesBothToTheService()
    {
        var access = new RecordingAccess();
        var http = Http(access);

        (await http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody()))).ShouldBeOfType<OkObjectResult>();
        (await http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody()))).ShouldBeOfType<OkObjectResult>();

        access.Calls.ShouldBe([$"accept:{UserId}", $"accept:{UserId}"]);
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
        access.Calls.ShouldBeEmpty();
    }

    // The property names are read without regard to case, as every body of the API.
    [Fact]
    public async Task AcceptAgreements_CamelCaseNames_AreRead()
    {
        var access = new RecordingAccess();
        var http = Http(access);

        var result = await http.AcceptAgreements(TestRequests.User("POST", """{"customerLicenseVersion":"0.3","dataProcessingVersion":"0.2"}"""));

        result.ShouldBeOfType<OkObjectResult>();
        access.Calls.ShouldBe([$"accept:{UserId}"]);
    }

    [Theory]
    [InlineData("", "The versions of the agreements are missing.")]
    [InlineData("null", "The versions of the agreements are missing.")]
    [InlineData("[1, 2]", "The request body is not the versions of the agreements (at $).")]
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

    // The service refuses an account that doesn't exist; the middleware answers 404.
    [Fact]
    public async Task AcceptAgreements_AccountThatDoesNotExist_ThrowsTheNotFoundOfTheService()
    {
        var access = new RecordingAccess { AccountExists = false };
        var http = Http(access);

        await Should.ThrowAsync<NotFoundException>(() => http.AcceptAgreements(TestRequests.User("POST", AgreementsSettings.CurrentVersionsBody())));

        access.Calls.ShouldBe([$"accept:{UserId}"]);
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
                AccessMap = new Dictionary<string, AccountRole>(),
                Agreements =
                [
                    new AgreementAcceptance
                    {
                        CustomerLicenseVersion = acceptance.CustomerLicenseVersion,
                        DataProcessingVersion = acceptance.DataProcessingVersion,
                        AcceptedAt = DateTimeOffset.UnixEpoch,
                        Path = acceptance.Path,
                    },
                ],
            });
        }

        public Task<Account?> GetAccountAsync(string id)
        {
            Calls.Add($"account:{id}");
            return Task.FromResult<Account?>(null);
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
