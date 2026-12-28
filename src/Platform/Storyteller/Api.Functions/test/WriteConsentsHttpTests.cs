using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Deleting;

using Microsoft.AspNetCore.Mvc;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The write consents of a person (424-335). Only a client app under ReadOnlyWithoutConsent asks, and only the person in a
// direct call sees, approves and revokes: an app that approved its own request would need no person at all. The role checks
// run as in a Release build in either build (UserRoleChecks.Enforce); machines, actors and the step-up are checked in every
// build. What a consent lets through is tested in ActorRestrictionMiddlewareTests.WriteConsents.cs.
public class WriteConsentsHttpTests
{
    private const string Project = "acme.web";

    private const string Target = """{"Organization":"acme","Project":"web"}""";

    private const string Approval = $$"""{"Code":"{{RecordingWriteConsents.Code}}"}""";

    private static readonly string Party = RecordingWriteConsents.Describe(RecordingWriteConsents.Party);

    private static readonly string Lookup = $"lookup:{TestRequests.UserId}:{RecordingWriteConsents.Code}";

    private static readonly string[] OfThePersonAlone =
    [
        nameof(WriteConsentsHttp.GetWriteConsents),
        nameof(WriteConsentsHttp.RevokeWriteConsent),
        nameof(WriteConsentsHttp.FindWriteConsentRequest),
        nameof(WriteConsentsHttp.ApproveWriteConsent),
    ];

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    [Fact]
    public async Task Ask_AnswersTheRequestWithItsCode()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(AccountRole.Contributor);
        var request = ConfigurationConditionalReadTests.WithHttpContext(Ask(), ifNoneMatch: null);

        var result = await http.RequestWriteConsent(request);

        var status = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<V1.Models.WriteConsentStatus>();
        status.Consent.ShouldBeNull();
        status.Request.ShouldBe(new V1.Models.WriteConsentRequest
        {
            Code = RecordingWriteConsents.Code,
            Organization = "acme",
            Project = "web",
            ActorId = TestRequests.ActorId,
            ClientId = TestRequests.ClientId,
            ExpiresAt = RecordingWriteConsents.Now.AddMinutes(15),
        });
        consents.Calls.ShouldBe([$"consent:{Party}", $"request:{Party}"]);
        ConfigurationConditionalReadTests.Headers(request).CacheControl.ToString().ShouldBe("no-store");
    }

    // While a consent holds there is no code: one that nobody needs would only invite a careless approval.
    [Fact]
    public async Task Ask_WhileAConsentHolds_AnswersItWithoutACode()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(AccountRole.Contributor);
        consents.Consents.Add(RecordingWriteConsents.Consent());

        var result = await http.RequestWriteConsent(Ask());

        var status = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<V1.Models.WriteConsentStatus>();
        status.Request.ShouldBeNull();
        status.Consent.ShouldBe(ConsentUntil(RecordingWriteConsents.Now.AddHours(24)));
        consents.Calls.ShouldBe([$"consent:{Party}"]);
    }

    // The person and a trusted client app write by the role alone, so there is nothing to ask for.
    [Fact]
    public async Task Ask_WithoutTheRestriction_IsAConflict()
    {
        var (http, consents) = Create(AccountRole.Contributor);

        foreach (var request in new[]
        {
            TestRequests.User("POST", Target),
            TestRequests.DelegatedUser([], "POST", Target, TestRequests.ClientId),
            TestRequests.DelegatedUser([ActorRestrictions.NoSecretReveal], "POST", Target, TestRequests.ClientId),
        })
        {
            var exception = await Should.ThrowAsync<ConflictException>(() => http.RequestWriteConsent(request));

            exception.Message.ShouldStartWith("There is nothing to ask for");
            ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(409);
        }

        consents.Calls.ShouldBeEmpty();
    }

    // The names of the body become keys of the storage, so they follow the rules of the names in a route.
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Organization":"acme"}""")]
    [InlineData("""{"Project":"web"}""")]
    [InlineData("""{"Organization":"acme.web","Project":"web"}""")]
    [InlineData("""{"Organization":"acme","Project":"Web"}""")]
    [InlineData("""{"Organization":"acme","Project":"web/default"}""")]
    public async Task Ask_ForNoProject_IsAnInvalidName(string? body)
    {
        var (http, consents) = Create(AccountRole.Contributor);

        var exception = await Should.ThrowAsync<InvalidInputException>(() => http.RequestWriteConsent(Ask(body)));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidName);
        exception.Message.ShouldStartWith("The body names the ");
        ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(400);
        consents.Calls.ShouldBeEmpty();
    }

    // A consent never gives a right the person has not, so a Reader is told so before a code is made.
    [Theory]
    [InlineData(AccountRole.None)]
    [InlineData(AccountRole.Reader)]
    public async Task AskAndApproval_WithoutTheContributorRole_AreForbidden(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(role);
        consents.Requests.Add(RecordingWriteConsents.Request());

        (await Should.ThrowAsync<AccessDeniedException>(() => http.RequestWriteConsent(Ask()))).ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        (await Should.ThrowAsync<AccessDeniedException>(() => http.ApproveWriteConsent(TestRequests.User("POST", Approval)))).ErrorCode.ShouldBe(ErrorCodes.AccessDenied);

        consents.Calls.ShouldBe([Lookup]);
    }

    // The project of the body and of the request behind the code is checked as the one of a route: a deleted one gets no code
    // and no consent.
    [Fact]
    public async Task AskAndApproval_ForADeletedProject_AreNotFound()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(AccountRole.Contributor);
        consents.Requests.Add(RecordingWriteConsents.Request());
        var ask = Ask();
        ask.FunctionContext.InstanceServices = new DeletedTargets().Project("acme", "web").Services();
        var approval = TestRequests.User("POST", Approval, new DeletedTargets().Project("acme", "web").Services());

        foreach (var call in new Func<Task>[] { () => http.RequestWriteConsent(ask), () => http.ApproveWriteConsent(approval) })
        {
            var result = ErrorResponseMapping.ToActionResult(await Should.ThrowAsync<TargetDeletedException>(call)).ShouldBeOfType<ObjectResult>();

            result.StatusCode.ShouldBe(404);
            result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted);
        }

        consents.Calls.ShouldBe([Lookup]);
    }

    // Each request below fails the one check and every later one.
    [Fact]
    public async Task TheChecksOfTheAsk_RunInTheirOrder()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(AccountRole.None);
        const string broken = """{"Organization":5}""";
        string[] restrictions = [ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnlyWithoutConsent];

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.RequestWriteConsent(UserOnlyRoutes.Machine("POST", broken)));
        await Should.ThrowAsync<ConflictException>(() => http.RequestWriteConsent(TestRequests.User("POST", broken)));
        (await Should.ThrowAsync<AccessDeniedException>(() => http.RequestWriteConsent(TestRequests.DelegatedUser(restrictions, "POST", broken)))).ErrorCode.ShouldBe(ErrorCodes.ActorReadOnly);
        ShouldBeBadRequest(await http.RequestWriteConsent(Ask(broken)), "The request body is not a project to write in (at $.Organization).");
        (await Should.ThrowAsync<InvalidInputException>(() => http.RequestWriteConsent(Ask("""{"Organization":"ACME","Project":"web"}""")))).ErrorCode.ShouldBe(ErrorCodes.InvalidName);
        (await Should.ThrowAsync<AccessDeniedException>(() => http.RequestWriteConsent(Ask()))).ErrorCode.ShouldBe(ErrorCodes.AccessDenied);

        consents.Calls.ShouldBeEmpty();
    }

    // What the person sees before the approval: which app asks to write in which project.
    [Fact]
    public async Task Lookup_AnswersTheRequestBehindTheCode()
    {
        var (http, consents) = Create(AccountRole.None);
        consents.Requests.Add(RecordingWriteConsents.Request());
        var request = ConfigurationConditionalReadTests.WithHttpContext(TestRequests.User("POST", Approval), ifNoneMatch: null);

        var result = await http.FindWriteConsentRequest(request);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBe(new V1.Models.WriteConsentRequest
        {
            Code = RecordingWriteConsents.Code,
            Organization = "acme",
            Project = "web",
            ActorId = TestRequests.ActorId,
            ClientId = TestRequests.ClientId,
            ExpiresAt = RecordingWriteConsents.Now.AddMinutes(15),
        });
        consents.Calls.ShouldBe([Lookup]);
        ConfigurationConditionalReadTests.Headers(request).CacheControl.ToString().ShouldBe("no-store");
    }

    // A wrong code and the code of another person get the same answer, which tells nobody that a code exists.
    [Theory]
    [InlineData("""{"Code":"000-000-000"}""", 1)]
    [InlineData(Approval, 1)]
    [InlineData("""{"Code":" "}""", 0)]
    [InlineData("{}", 0)]
    public async Task LookupAndApproval_OfACodeThatIsNotThePersons_AreNotFound(string body, int lookups)
    {
        var (http, consents) = Create(AccountRole.Contributor);
        consents.Requests.Add(RecordingWriteConsents.Request(RecordingWriteConsents.Party with { AccountId = "user-2" }));

        foreach (var call in new Func<Task>[] { () => http.FindWriteConsentRequest(TestRequests.User("POST", body)), () => http.ApproveWriteConsent(TestRequests.User("POST", body)) })
        {
            consents.Calls.Clear();

            ShouldBeNoRequest(await Should.ThrowAsync<NotFoundException>(call));

            consents.Calls.Count.ShouldBe(lookups);
        }
    }

    // As every route with a JSON body.
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    public async Task LookupAndApproval_WithoutABody_AreBadRequests(string? body)
    {
        var (http, consents) = Create(AccountRole.Contributor);

        ShouldBeBadRequest(await http.FindWriteConsentRequest(TestRequests.User("POST", body)), "The code is missing.");
        ShouldBeBadRequest(await http.ApproveWriteConsent(TestRequests.User("POST", body)), "The code is missing.");

        consents.Calls.ShouldBeEmpty();
    }

    // The person is the caller the access audit records, without an actor.
    [Theory]
    [InlineData(null, 24)]
    [InlineData(1, 1)]
    [InlineData(168, 168)]
    public async Task Approval_GivesTheConsentForTheHours(int? hours, int expected)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(AccountRole.Contributor);
        consents.Requests.Add(RecordingWriteConsents.Request());

        var result = await http.ApproveWriteConsent(TestRequests.User("POST", ApprovalFor(hours)));

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBe(ConsentUntil(RecordingWriteConsents.Now.AddHours(expected)));
        consents.Calls.ShouldBe([Lookup, $"approve:{TestRequests.UserId}:{RecordingWriteConsents.Code}:{expected}"]);
        consents.LastCaller.ShouldBeUserCaller();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(169)]
    public async Task Approval_ForOtherHours_IsABadRequest(int hours)
    {
        var (http, consents) = Create(AccountRole.Contributor);
        consents.Requests.Add(RecordingWriteConsents.Request());

        ShouldBeBadRequest(await http.ApproveWriteConsent(TestRequests.User("POST", ApprovalFor(hours))), "ExpiresInHours must be 1 to 168.");

        consents.Calls.ShouldBeEmpty();
    }

    // The code works once: the request was there at the lookup, and another approval used it before this one.
    [Fact]
    public async Task Approval_OfARequestUsedMeanwhile_IsNotFound()
    {
        var (http, consents) = Create(AccountRole.Contributor);
        consents.Requests.Add(RecordingWriteConsents.Request());
        consents.IsRequestUsedMeanwhile = true;

        ShouldBeNoRequest(await Should.ThrowAsync<NotFoundException>(() => http.ApproveWriteConsent(TestRequests.User("POST", Approval))));

        consents.Calls.Count.ShouldBe(2);
    }

    // What a new sign-in can't fix comes first, and the sign-in last, so nobody signs in again only to be refused. Each
    // request below fails the one check and every later one.
    [Fact]
    public async Task TheChecksOfTheApproval_RunInTheirOrder()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        const string broken = """{"Code":5,"ExpiresInHours":0}""";
        const string unknown = "000-000-000";
        var (noRole, unapproved) = Create(AccountRole.Reader);
        unapproved.Requests.Add(RecordingWriteConsents.Request());

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => noRole.ApproveWriteConsent(UserOnlyRoutes.Machine("POST", broken)));
        (await Should.ThrowAsync<AccessDeniedException>(() => noRole.ApproveWriteConsent(TestRequests.DelegatedUser([], "POST", broken).WithSignIn(TestRequests.StaleSignIn))))
            .ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        ShouldBeBadRequest(await noRole.ApproveWriteConsent(Stale(broken)), "The request body is not an approval of a write consent (at $.Code).");
        ShouldBeBadRequest(await noRole.ApproveWriteConsent(Stale(ApprovalFor(0, unknown))), "ExpiresInHours must be 1 to 168.");
        ShouldBeNoRequest(await Should.ThrowAsync<NotFoundException>(() => noRole.ApproveWriteConsent(Stale(ApprovalFor(1, unknown)))));
        (await Should.ThrowAsync<AccessDeniedException>(() => noRole.ApproveWriteConsent(Stale(Approval)))).ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        unapproved.Calls.ShouldAllBe(call => call.StartsWith("lookup:"));

        var (http, consents) = Create(AccountRole.Contributor);
        consents.Requests.Add(RecordingWriteConsents.Request());

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.ApproveWriteConsent(Stale(Approval)));
        consents.Calls.ShouldBe([Lookup]);

        (await http.ApproveWriteConsent(TestRequests.User("POST", Approval))).ShouldBeOfType<OkObjectResult>();
    }

    // The list and the revoke ask for no role: a person who lost it still sees and takes back what they gave. Nor for a
    // recent sign-in, because a revoke only takes access away.
    [Fact]
    public async Task ListAndRevoke_AreForThePersonsOwnConsents()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, consents) = Create(AccountRole.None);
        consents.Consents.Add(RecordingWriteConsents.Consent());
        consents.Consents.Add(RecordingWriteConsents.Consent(RecordingWriteConsents.Party with { AccountId = "user-2" }) with { Id = "ffffffffffff" });

        var listed = await http.GetWriteConsents(TestRequests.User());
        var revoked = await http.RevokeWriteConsent(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), RecordingWriteConsents.ConsentId);

        listed.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<V1.Models.WriteConsent>>()
            .ShouldHaveSingleItem().ShouldBe(ConsentUntil(RecordingWriteConsents.Now.AddHours(24)));
        revoked.ShouldBeOfType<NoContentResult>();
        consents.LastCaller.ShouldBeUserCaller();

        foreach (var id in new[] { RecordingWriteConsents.ConsentId, "ffffffffffff" })
        {
            var missing = await Should.ThrowAsync<NotFoundException>(() => http.RevokeWriteConsent(TestRequests.User("DELETE"), id));

            missing.ErrorCode.ShouldBe(ErrorCodes.NotFound, id);
            ErrorResponseMapping.ToActionResult(missing).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(404);
        }
    }

    // No actor sees or gives a consent, a trusted one neither, and a machine has no person to ask.
    [Fact]
    public async Task EveryRouteOfThePerson_RefusesActorsAndMachines()
    {
        foreach (var function in OfThePersonAlone)
        {
            var (http, consents) = Create(AccountRole.Contributor);
            consents.Requests.Add(RecordingWriteConsents.Request());
            consents.Consents.Add(RecordingWriteConsents.Consent());

            foreach (var restrictions in new string[][] { [], [ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnlyWithoutConsent] })
            {
                var request = TestRequests.DelegatedUser(restrictions, MethodOf(function), Approval, TestRequests.ClientId);
                var exception = await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, function, request));

                exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted, function);
                exception.Message.ShouldBe(ActorRefusedOperations.WriteConsentMessage, function);
            }

            await UserOnlyRoutes.ShouldRefuseMachineAsync(() => CallAsync(http, function, UserOnlyRoutes.Machine(MethodOf(function), Approval)));
            consents.Calls.ShouldBeEmpty(function);
        }
    }

    // The token must act for a user (User.Impersonation), as on every route of the person; Debug builds don't check it.
    [Fact]
    public async Task ATokenThatDoesNotActForAUser_IsUnauthorized()
    {
        if (DevAuth)
        {
            return;
        }

        foreach (var function in OfThePersonAlone.Append(nameof(WriteConsentsHttp.RequestWriteConsent)))
        {
            var (http, consents) = Create(AccountRole.Contributor);

            var exception = await Should.ThrowAsync<Microsoft.IdentityModel.Tokens.SecurityTokenException>(() => CallAsync(http, function, UserOnlyRoutes.NotActingForAUser(MethodOf(function), Approval)));

            exception.Message.ShouldBe(UserOnlyRoutes.NotActingForAUserMessage, function);
            consents.Calls.ShouldBeEmpty(function);
        }
    }

    // The person of TestRequests with the role on acme.web.
    private static (WriteConsentsHttp Http, RecordingWriteConsents Consents) Create(AccountRole role)
    {
        var (access, _) = MapAccess.Create(new Dictionary<string, AccountRole> { [Project] = role });
        var consents = new RecordingWriteConsents();
        return (new WriteConsentsHttp(access, consents, FunctionTestDoubles.ApiJsonOptions), consents);
    }

    // The ask of the client app of TestRequests, as its token leaves it: no reveal, and read-only without a consent.
    private static TestHttpRequestData Ask(string? body = Target)
    {
        return TestRequests.DelegatedUser([ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnlyWithoutConsent], "POST", body, TestRequests.ClientId);
    }

    private static TestHttpRequestData Stale(string body)
    {
        return TestRequests.User("POST", body).WithSignIn(TestRequests.StaleSignIn);
    }

    private static string ApprovalFor(int? hours, string code = RecordingWriteConsents.Code)
    {
        return hours is null ? $$"""{"Code":"{{code}}"}""" : $$"""{"Code":"{{code}}","ExpiresInHours":{{hours}}}""";
    }

    private static V1.Models.WriteConsent ConsentUntil(DateTimeOffset expiresAt)
    {
        return new V1.Models.WriteConsent
        {
            Id = RecordingWriteConsents.ConsentId,
            Organization = "acme",
            Project = "web",
            ActorId = TestRequests.ActorId,
            ClientId = TestRequests.ClientId,
            GivenAt = RecordingWriteConsents.Now,
            ExpiresAt = expiresAt,
        };
    }

    private static string MethodOf(string function)
    {
        return function switch
        {
            nameof(WriteConsentsHttp.GetWriteConsents) => "GET",
            nameof(WriteConsentsHttp.RevokeWriteConsent) => "DELETE",
            _ => "POST",
        };
    }

    private static Task<IActionResult> CallAsync(WriteConsentsHttp http, string function, TestHttpRequestData request)
    {
        return function switch
        {
            nameof(WriteConsentsHttp.RequestWriteConsent) => http.RequestWriteConsent(request),
            nameof(WriteConsentsHttp.GetWriteConsents) => http.GetWriteConsents(request),
            nameof(WriteConsentsHttp.RevokeWriteConsent) => http.RevokeWriteConsent(request, RecordingWriteConsents.ConsentId),
            nameof(WriteConsentsHttp.FindWriteConsentRequest) => http.FindWriteConsentRequest(request),
            nameof(WriteConsentsHttp.ApproveWriteConsent) => http.ApproveWriteConsent(request),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, "Not a route of the write consents."),
        };
    }

    private static void ShouldBeBadRequest(IActionResult result, string message)
    {
        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe(message);
    }

    private static void ShouldBeNoRequest(NotFoundException exception)
    {
        exception.ErrorCode.ShouldBe(ErrorCodes.WriteConsentRequestNotFound);
        ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(404);
    }
}
