using System.Net;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.ChangeEvents;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The webhooks of a project's change events (spec 424-49, section 8.3) over a store in memory: Administrators only, never
// machines, checked before anything is read; every change after a recent sign-in, the refusals a new sign-in cannot lift
// (a body against the rules, a webhook that does not exist) before the step-up; the URL and the secret in no list or
// read, the secret only in the create and the rotation, never cached, and never to an actor under NoSecretReveal; the
// limit of the project; and 501 past the access check while change events are off. Users get the role check of a Release
// build where a test needs it (UserRoleChecks.Enforce); Debug builds (DEV_AUTH) serve requests without an identity.
public class WebhooksHttpTests
{
    private const string Org = "acme";
    private const string Project = "billing";
    private const string Url = "https://hooks.example.com/services/T000/secret-token";
    private const string MissingId = "0f8fad5bd9cb469fa16570867728950e";

    // Where the ASP.NET Core integration keeps the HttpContext of an invocation (FunctionContext.GetHttpContext).
    private const string HttpContextItem = "HttpRequestContext";

    private const string AdministratorMessage = "Only a user with the Administrator role may call this operation; machines cannot.";

    private readonly InMemoryWebhookEndpointStore _store = new();
    private readonly Base64ValueProtector _protector = new();

    private static bool DevAuth => Security.HttpRequestDataExtensions.IsDevelopmentAuthentication;

    [Theory]
    [InlineData(AccountRole.Reader)]
    [InlineData(AccountRole.Contributor)]
    [InlineData(AccountRole.ContributorWithSecrets)]
    public async Task EveryOperation_RefusesRolesBelowAdministrator_BeforeAnythingIsRead(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var http = Http(role: role);

        foreach (var call in Calls(http, (method, body) => TestRequests.User(method, body)))
        {
            (await Should.ThrowAsync<AccessDeniedException>(call)).ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        }

        NothingWasReadOrWritten();
    }

    [Theory]
    [InlineData(AccountRole.Administrator)]
    [InlineData(AccountRole.Owner)]
    public async Task AdministratorsAndOwners_ManageTheWebhooks(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var http = Http(role: role);

        var created = await CreateAsync(http, new WebhookCreate { Url = Url, Description = "Slack", Views = ["default"], Types = ["configuration"] });
        var list = (await http.ListWebhooks(TestRequests.User(), Org, Project)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<Webhook>>()!;
        var read = (await http.GetWebhook(TestRequests.User(), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Webhook>();
        var updated = (await http.UpdateWebhook(Put(new WebhookUpdate { Description = "Teams", Enabled = false }), Org, Project, created.Id))
            .ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Webhook>();
        var rotated = (await http.RotateWebhookSecret(TestRequests.User("POST"), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<WebhookWithSecret>();

        created.Endpoint.ShouldBe("https://hooks.example.com/…");
        created.Views.ShouldBe(["default"]);
        created.Types.ShouldBe(["configuration"]);
        created.Created.By.Id.ShouldBe(TestRequests.UserId);
        list.ShouldHaveSingleItem().Id.ShouldBe(created.Id);
        read.Description.ShouldBe("Slack");
        updated.Description.ShouldBe("Teams");
        updated.Enabled.ShouldBeFalse();
        updated.Fingerprint.ShouldBe(created.Fingerprint, "a missing Url keeps the URL");
        rotated.SecretVersion.ShouldBe(2UL);
        rotated.Secret.ShouldNotBe(created.Secret);

        (await http.DeleteWebhook(TestRequests.User("DELETE"), Org, Project, created.Id)).ShouldBeOfType<NoContentResult>();
        _store.All.ShouldBeEmpty();
    }

    // Spec 7.4: a machine is refused in every build, whatever its credentials carry, before anything is read.
    [Fact]
    public async Task Machines_AreRefusedInEveryBuild_BeforeAnythingIsRead()
    {
        foreach (var call in Calls(Http(), (method, body) => UserOnlyRoutes.Machine(method, body)))
        {
            await UserOnlyRoutes.ShouldRefuseMachineAsync(call, AdministratorMessage);
        }

        NothingWasReadOrWritten();
    }

    // Data scopes in a user token do not stand in for User.Impersonation: 401 in Release builds; Debug builds (DEV_AUTH)
    // skip the check, and serve a request without an identity.
    [Fact]
    public async Task ACallerThatDoesNotActForAUser_IsUnauthorized()
    {
        if (DevAuth)
        {
            (await Http().ListWebhooks(Anonymous(), Org, Project)).ShouldBeOfType<OkObjectResult>();
            return;
        }

        foreach (var call in Calls(Http(), (method, body) => UserOnlyRoutes.NotActingForAUser(method, body)))
        {
            (await Should.ThrowAsync<SecurityTokenException>(call)).Message.ShouldBe(UserOnlyRoutes.NotActingForAUserMessage);
        }

        await Should.ThrowAsync<SecurityTokenException>(() => Http().ListWebhooks(Anonymous(), Org, Project));
        NothingWasReadOrWritten();
    }

    // A webhook sends the project's activity to another system (Auth:StepUp), in every build; the reads do not need it.
    [Fact]
    public async Task EveryChange_WithAStaleSignIn_RequiresAStepUp_AndTheReadsDoNot()
    {
        var http = Http();
        var created = await CreateAsync(http, new WebhookCreate { Url = Url });
        _store.Calls.Clear();
        var protections = _protector.Calls;

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.CreateWebhook(Post(new WebhookCreate { Url = Url }).WithSignIn(TestRequests.StaleSignIn), Org, Project));
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.UpdateWebhook(Put(new WebhookUpdate { Description = "x" }).WithSignIn(TestRequests.StaleSignIn), Org, Project, created.Id));
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.RotateWebhookSecret(TestRequests.User("POST").WithSignIn(TestRequests.StaleSignIn), Org, Project, created.Id));
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.DeleteWebhook(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Org, Project, created.Id));

        _store.Calls.ShouldAllBe(call => call.StartsWith("get:", StringComparison.Ordinal), "nothing is counted, created, replaced or deleted");
        _protector.Calls.ShouldBe(protections);

        (await http.ListWebhooks(TestRequests.User().WithSignIn(TestRequests.StaleSignIn), Org, Project)).ShouldBeOfType<OkObjectResult>();
        (await http.GetWebhook(TestRequests.User().WithSignIn(TestRequests.StaleSignIn), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>();
    }

    // A signing secret lets its holder forge the project's events, so an actor under NoSecretReveal may not receive one, in
    // every build; it may still change or delete a webhook.
    [Fact]
    public async Task CreateAndRotate_ThroughAnActorUnderNoSecretReveal_AreActorRestricted_UpdateAndDeleteAreNot()
    {
        var http = Http();
        var created = await CreateAsync(http, new WebhookCreate { Url = Url });

        (await Should.ThrowAsync<AccessDeniedException>(() => http.CreateWebhook(Delegated(Post(new WebhookCreate { Url = Url })), Org, Project)))
            .ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        (await Should.ThrowAsync<AccessDeniedException>(() => http.RotateWebhookSecret(Delegated(TestRequests.User("POST")), Org, Project, created.Id)))
            .ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        _store.All.ShouldHaveSingleItem().SecretVersion.ShouldBe(1UL);

        (await http.UpdateWebhook(Delegated(Put(new WebhookUpdate { Description = "via mcp" })), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>();
        (await http.DeleteWebhook(Delegated(TestRequests.User("DELETE")), Org, Project, created.Id)).ShouldBeOfType<NoContentResult>();
    }

    [Fact]
    public async Task TheSecret_IsAnsweredOnlyByTheCreateAndTheRotation_NeverCached()
    {
        var http = Http();
        var create = WithHttpContext(Post(new WebhookCreate { Url = Url }));

        var result = (await http.CreateWebhook(create, Org, Project)).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        var created = result.Value.ShouldBeOfType<WebhookWithSecret>();
        created.Secret.ShouldStartWith(WebhookSecrets.Prefix);
        NoStore(create).ShouldBeTrue();

        var rotate = WithHttpContext(TestRequests.User("POST"));
        var rotated = (await http.RotateWebhookSecret(rotate, Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<WebhookWithSecret>();
        rotated.Secret.ShouldStartWith(WebhookSecrets.Prefix);
        NoStore(rotate).ShouldBeTrue();

        var get = WithHttpContext(TestRequests.User());
        var list = WithHttpContext(TestRequests.User());
        var update = WithHttpContext(Put(new WebhookUpdate { Description = "x" }));
        var read = (await http.GetWebhook(get, Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value;
        var listed = (await http.ListWebhooks(list, Org, Project)).ShouldBeOfType<OkObjectResult>().Value;
        var updated = (await http.UpdateWebhook(update, Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value;

        foreach (var value in new[] { read, listed, updated })
        {
            var json = JsonSerializer.Serialize(value, FunctionTestDoubles.ApiJsonSerializerOptions);
            json.ShouldNotContain(WebhookSecrets.Prefix);
            json.ShouldNotContain("\"Secret\"");
            json.ShouldNotContain(created.Secret);
            json.ShouldNotContain(rotated.Secret);
        }

        read.ShouldBeOfType<Webhook>();
        updated.ShouldBeOfType<Webhook>();
        NoStore(get).ShouldBeFalse();
        NoStore(list).ShouldBeFalse();
        NoStore(update).ShouldBeFalse();
    }

    // A webhook URL is often a credential itself (Slack, Teams, ?code=): no answer shows it, only its host and fingerprint.
    [Fact]
    public async Task NoAnswer_ShowsTheUrl()
    {
        var http = Http();
        var created = await CreateAsync(http, new WebhookCreate { Url = Url + "?code=key-in-query" });
        var answers = new object?[]
        {
            created,
            (await http.ListWebhooks(TestRequests.User(), Org, Project)).ShouldBeOfType<OkObjectResult>().Value,
            (await http.GetWebhook(TestRequests.User(), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value,
            (await http.UpdateWebhook(Put(new WebhookUpdate { Url = "https://other.example.org/x?code=another-key" }), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value,
            (await http.RotateWebhookSecret(TestRequests.User("POST"), Org, Project, created.Id)).ShouldBeOfType<OkObjectResult>().Value,
        };

        foreach (var answer in answers)
        {
            var json = JsonSerializer.Serialize(answer, answer!.GetType(), FunctionTestDoubles.ApiJsonSerializerOptions);
            json.ShouldNotContain("secret-token");
            json.ShouldNotContain("key-in-query");
            json.ShouldNotContain("another-key");
            json.ShouldNotContain("\"Url\"");
            json.ShouldContain("\"Fingerprint\"");
            json.ShouldContain("\"Endpoint\"");
        }
    }

    // The rules of the body are refused before the step-up, which a new sign-in cannot help, and before anything is stored.
    [Theory]
    [InlineData("""{"Url":"http://hooks.example.com/x"}""", ErrorCodes.InvalidWebhookUrl)]
    [InlineData("""{"Url":"https://hooks.example.com/x#fragment"}""", ErrorCodes.InvalidWebhookUrl)]
    [InlineData("""{"Url":"https://hooks.example.com/x","Views":["not/a/view"]}""", ErrorCodes.InvalidName)]
    [InlineData("""{"Url":"https://hooks.example.com/x","Types":["annotations"]}""", ErrorCodes.InvalidEventType)]
    public async Task Create_ABodyAgainstTheRules_Is400_BeforeTheStepUp(string body, string errorCode)
    {
        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => Http().CreateWebhook(TestRequests.User("POST", body).WithSignIn(TestRequests.StaleSignIn), Org, Project));

        exception.ErrorCode.ShouldBe(errorCode);
        NothingWasReadOrWritten();
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"Url":42}""")]
    [InlineData("""{"Description":"no url"}""")]
    [InlineData("not json")]
    public async Task Create_ABodyThatIsNoWebhook_Is400InvalidWebhook(string body)
    {
        var result = (await Http().CreateWebhook(TestRequests.User("POST", body), Org, Project)).ShouldBeOfType<BadRequestObjectResult>();

        result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.InvalidWebhook);
        NothingWasReadOrWritten();
    }

    [Fact]
    public async Task Create_ABodyAboveItsLimit_Is413()
    {
        var body = FunctionTestDoubles.ToJsonBody(new WebhookCreate { Url = Url, Description = new string('d', RequestBodyLimits.Webhook) });

        var result = (await Http().CreateWebhook(TestRequests.User("POST", body), Org, Project)).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe((int)HttpStatusCode.RequestEntityTooLarge);
        NothingWasReadOrWritten();
    }

    [Fact]
    public async Task Update_ABodyAgainstTheRules_Is400_BeforeTheStepUp()
    {
        var http = Http();
        var created = await CreateAsync(http, new WebhookCreate { Url = Url });

        var exception = await Should.ThrowAsync<InvalidInputException>(
            () => http.UpdateWebhook(Put(new WebhookUpdate { Url = "https://10.0.0.1/hooks" }).WithSignIn(TestRequests.StaleSignIn), Org, Project, created.Id));

        exception.ErrorCode.ShouldBe(ErrorCodes.InvalidWebhookUrl);
        (await http.UpdateWebhook(TestRequests.User("PUT", string.Empty), Org, Project, created.Id)).ShouldBeOfType<BadRequestObjectResult>()
            .Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.InvalidWebhook);
    }

    // A webhook that does not exist is 404, before the step-up; an id that is no webhook id too.
    [Theory]
    [InlineData(MissingId)]
    [InlineData("not-a-webhook")]
    public async Task AWebhookThatDoesNotExist_Is404_BeforeTheStepUp(string id)
    {
        var http = Http();

        foreach (var call in new Func<Task>[]
                 {
                     () => http.GetWebhook(TestRequests.User(), Org, Project, id),
                     () => http.UpdateWebhook(Put(new WebhookUpdate()).WithSignIn(TestRequests.StaleSignIn), Org, Project, id),
                     () => http.RotateWebhookSecret(TestRequests.User("POST").WithSignIn(TestRequests.StaleSignIn), Org, Project, id),
                     () => http.DeleteWebhook(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Org, Project, id),
                 })
        {
            (await Should.ThrowAsync<NotFoundException>(call)).ErrorCode.ShouldBe(ErrorCodes.WebhookNotFound);
        }

        _protector.Calls.ShouldBe(0);
    }

    // A webhook of another project is not found through this one.
    [Fact]
    public async Task AWebhookOfAnotherProject_IsNotFound()
    {
        var http = Http();
        var created = await CreateAsync(http, new WebhookCreate { Url = Url });

        await Should.ThrowAsync<NotFoundException>(() => http.GetWebhook(TestRequests.User(), Org, "payroll", created.Id));
        await Should.ThrowAsync<NotFoundException>(() => http.DeleteWebhook(TestRequests.User("DELETE"), Org, "payroll", created.Id));
        (await http.ListWebhooks(TestRequests.User(), Org, "payroll")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<Webhook>>()!.ShouldBeEmpty();
        _store.All.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Create_AboveTheLimitOfTheProject_Is409WebhookLimitReached()
    {
        var http = Http(options: new ChangeEventsOptions { Enabled = true, Webhooks = new ChangeEventWebhookOptions { MaxPerProject = 1 } });
        await CreateAsync(http, new WebhookCreate { Url = Url });

        var exception = await Should.ThrowAsync<ConflictException>(() => http.CreateWebhook(Post(new WebhookCreate { Url = Url }), Org, Project));

        exception.ErrorCode.ShouldBe(ErrorCodes.WebhookLimitReached);
        _store.All.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task TheFeatureOff_Is501_AfterTheAccessCheck_BeforeAnythingIsRead()
    {
        var off = new ChangeEventsOptions { Enabled = false };

        foreach (var call in Calls(Http(options: off), (method, body) => TestRequests.User(method, body)))
        {
            (await Should.ThrowAsync<FeatureNotConfiguredException>(call)).ErrorCode.ShouldBe(ErrorCodes.ChangeEventsNotConfigured);
        }

        // the access first: a machine, and a user without the role, are refused before the 501
        foreach (var call in Calls(Http(options: off), (method, body) => UserOnlyRoutes.Machine(method, body)))
        {
            await UserOnlyRoutes.ShouldRefuseMachineAsync(call, AdministratorMessage);
        }

        using (UserRoleChecks.Enforce())
        {
            foreach (var call in Calls(Http(role: AccountRole.Contributor, options: off), (method, body) => TestRequests.User(method, body)))
            {
                await Should.ThrowAsync<AccessDeniedException>(call);
            }
        }

        NothingWasReadOrWritten();
    }

    // Each of the six operations with a request of the caller, a body where it takes one, and an id that exists or not.
    private static IEnumerable<Func<Task>> Calls(WebhooksHttp http, Func<string, string?, TestHttpRequestData> caller)
    {
        var create = FunctionTestDoubles.ToJsonBody(new WebhookCreate { Url = Url });
        var update = FunctionTestDoubles.ToJsonBody(new WebhookUpdate { Description = "x" });

        yield return () => http.ListWebhooks(caller("GET", null), Org, Project);
        yield return () => http.CreateWebhook(caller("POST", create), Org, Project);
        yield return () => http.GetWebhook(caller("GET", null), Org, Project, MissingId);
        yield return () => http.UpdateWebhook(caller("PUT", update), Org, Project, MissingId);
        yield return () => http.RotateWebhookSecret(caller("POST", null), Org, Project, MissingId);
        yield return () => http.DeleteWebhook(caller("DELETE", null), Org, Project, MissingId);
    }

    private static TestHttpRequestData Post(WebhookCreate create) => TestRequests.User("POST", FunctionTestDoubles.ToJsonBody(create));

    private static TestHttpRequestData Put(WebhookUpdate update) => TestRequests.User("PUT", FunctionTestDoubles.ToJsonBody(update));

    // The user through the actor mcp under NoSecretReveal, as the bearer middleware leaves a Storyteller user token.
    private static TestHttpRequestData Delegated(TestHttpRequestData request)
    {
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedActor] = TestRequests.ActorId;
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedRestrictions] = new[] { ActorRestrictions.NoSecretReveal };
        return request;
    }

    private static TestHttpRequestData Anonymous()
    {
        var (_, request) = FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider());
        return request;
    }

    private static TestHttpRequestData WithHttpContext(TestHttpRequestData request)
    {
        request.FunctionContext.Items[HttpContextItem] = new DefaultHttpContext();
        return request;
    }

    private static bool NoStore(HttpRequestData request)
    {
        var context = (HttpContext)request.FunctionContext.Items[HttpContextItem];
        return context.Response.Headers.CacheControl == "no-store";
    }

    private static async Task<WebhookWithSecret> CreateAsync(WebhooksHttp http, WebhookCreate create)
    {
        var result = (await http.CreateWebhook(Post(create), Org, Project)).ShouldBeOfType<ObjectResult>();
        result.StatusCode.ShouldBe(StatusCodes.Status201Created);
        return result.Value.ShouldBeOfType<WebhookWithSecret>();
    }

    private void NothingWasReadOrWritten()
    {
        _store.Calls.ShouldBeEmpty("nothing of the webhooks is read or written before the checks pass");
        _protector.Calls.ShouldBe(0);
    }

    // Users have the role (Administrator by default) on every project; change events are on unless options say otherwise.
    private WebhooksHttp Http(AccountRole role = AccountRole.Administrator, ChangeEventsOptions? options = null)
    {
        var resolved = Options.Create(options ?? new ChangeEventsOptions { Enabled = true });
        var service = new WebhookService(_store, new InMemoryChangeEventCursorStore(), _protector, new FixedKeyValuePolicies(), resolved);
        return new WebhooksHttp(new RoleAccess(role), service, resolved, FunctionTestDoubles.ApiJsonOptions);
    }
}
