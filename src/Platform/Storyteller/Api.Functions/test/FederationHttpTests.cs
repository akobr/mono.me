using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Federation;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class FederationHttpTests
{
    private const string Org = "org1";
    private const string Project = "proj1";
    private const string MachineId = "3f2c6a8e-6c1d-4a59-9a47-0a2f4f4c1b2d";
    private const string Audience = "urn:storyteller:2s.platform:api";
    private const string GitHubIssuer = "https://token.actions.githubusercontent.com";
    private const string FormContentType = "application/x-www-form-urlencoded";
    private const string TokenUrl = "https://api.example/api/v1/org1/proj1/access/token";

    // A public key of someone else, as an inline JWKS.
    private const string AttackerJwks = """{"keys":[{"kty":"RSA","kid":"attacker-1","use":"sig","alg":"RS256","n":"0vx7agoebGcQSuuPiLJXZptN9nndrQmbXEps2aiAFbWhM78LhWx4cbbfAAtVT86zwu1RK7aPFFxuhDR1L6tSoc_BJECPebWKRXjBZCiFV4n3oknjhMstn64tZ_2W-5JsGY4Hc5n9yBXArwl93lqt7_RN5w6Cf0h4QyQ5v-65YGjQR0_FDW2QvzqY368QQMicAtaSqzs8KJZgnYb9c7d0zgdAZHzu6qMQvRL5hajrn1n91CbOpbISD08qNLyrdkt-bFTWhAI4vMQFh6WeZu0fM4lFd2NcRwr3XPksINHaQ-G_xBniIqbw0Ls1jF44-csFCur-kEgU8awapJzKnqDKgw","e":"AQAB"}]}""";

    private static readonly FederatedIssuer SharedGitHub = new()
    {
        Name = "github",
        Issuer = GitHubIssuer,
        RequiredClaims = new Dictionary<string, IReadOnlyList<string>> { ["repository_owner_id"] = ["123456"] },
    };

    private readonly FederationAccessService _access = new();
    private readonly InMemoryFederatedIssuerStore _issuers = new();
    private readonly RecordingTokenExchange _exchange = new();
    private readonly FederationOptions _options = new() { Issuer = "urn:storyteller:2s.platform", Audience = Audience };

    // The store of the handlers: _issuers, with the writes and their callers recorded. Tests seed _issuers directly.
    private readonly RecordingIssuerStore _issuerWrites;

    public FederationHttpTests()
    {
        _issuerWrites = new RecordingIssuerStore(_issuers);
    }

    private static bool DevAuth => Security.HttpRequestDataExtensions.IsDevelopmentAuthentication;

    private FederationHttp Http => new(_access, _issuerWrites, _exchange, Options.Create(_options), FunctionTestDoubles.ApiJsonOptions, NullLogger<FederationHttp>.Instance);

    // Token endpoint: form and parameters
    [Fact]
    public async Task Token_ValidForm_IsExchangedAndAnsweredWithSnakeCaseAndNoStore()
    {
        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters())), Org, Project);

        var (status, body) = await ReadAsync(response);
        status.ShouldBe(HttpStatusCode.OK);
        body.GetProperty("access_token").GetString().ShouldBe("storyteller-token");
        body.GetProperty("issued_token_type").GetString().ShouldBe(OAuthTokenExchange.TokenTypes.AccessToken);
        body.GetProperty("token_type").GetString().ShouldBe("Bearer");
        body.GetProperty("expires_in").GetInt32().ShouldBe(900);
        body.GetProperty("scope").GetString().ShouldBe("Annotation.Read Configuration.Read");
        body.EnumerateObject().Select(property => property.Name).ShouldBe(["access_token", "issued_token_type", "token_type", "expires_in", "scope"], ignoreOrder: true);
        Header(response, "Content-Type").ShouldBe("application/json; charset=utf-8");
        Header(response, "Cache-Control").ShouldBe("no-store");
        Header(response, "Pragma").ShouldBe("no-cache");
        response.Headers.Contains("Retry-After").ShouldBeFalse();

        var request = _exchange.Requests.ShouldHaveSingleItem();
        request.Organization.ShouldBe(Org);
        request.Project.ShouldBe(Project);
        request.MachineId.ShouldBe(MachineId);
        request.SubjectToken.ShouldBe("eyJhbGciOiJSUzI1NiJ9.eyJpc3MiOiJ4In0.c2ln");
        request.SubjectTokenType.ShouldBe(OAuthTokenExchange.TokenTypes.Jwt);
        request.Scopes.ShouldBeNull();
        request.RequestedTokenType.ShouldBe(OAuthTokenExchange.TokenTypes.AccessToken);
    }

    [Fact]
    public async Task Token_ScopeAndRequestedTokenType_AreHandedOver()
    {
        var body = Form(TokenParameters(("requested_token_type", OAuthTokenExchange.TokenTypes.Jwt))) + "&scope=Annotation.Read+Configuration.Read";

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
        var request = _exchange.Requests.ShouldHaveSingleItem();
        request.Scopes.ShouldBe(["Annotation.Read", "Configuration.Read"]);
        request.RequestedTokenType.ShouldBe(OAuthTokenExchange.TokenTypes.Jwt);
    }

    [Theory]
    [InlineData("application/x-www-form-urlencoded; charset=utf-8")]
    [InlineData("Application/X-WWW-Form-Urlencoded")]
    public async Task Token_FormContentTypeWithParameters_IsAccepted(string contentType)
    {
        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters()), contentType), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json")]
    [InlineData("multipart/form-data; boundary=x")]
    public async Task Token_OtherContentType_IsInvalidRequest(string? contentType)
    {
        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters()), contentType), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "The content type must be application/x-www-form-urlencoded.");
        _exchange.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Token_BodyOverTheLimit_IsInvalidRequestWithoutParsing()
    {
        var body = Form(TokenParameters(("padding", new string('a', FederationHttp.MaxTokenRequestBytes))));

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "The request body exceeds 32768 bytes.");
        _exchange.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Token_BodyAtTheLimit_IsParsed()
    {
        var form = Form(TokenParameters()) + "&padding=";
        var body = form + new string('a', FederationHttp.MaxTokenRequestBytes - form.Length);

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("client_id")]
    [InlineData("subject_token")]
    [InlineData("grant_type")]
    public async Task Token_ParameterGivenTwice_IsInvalidRequest(string name)
    {
        var body = Form(TokenParameters()) + $"&{name}=again";

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", $"The parameter {name} is given more than once.");
        _exchange.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Token_UnknownParameterGivenTwice_IsInvalidRequestWithoutEchoingIt()
    {
        var body = Form(TokenParameters(("custom", "1"), ("custom", "2")));

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "A parameter is given more than once.");
    }

    [Fact]
    public async Task Token_RepeatedAudienceAndResourceOfThisApi_AreAccepted()
    {
        var body = Form(TokenParameters(("audience", Audience), ("audience", Audience), ("resource", Audience)));

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("audience", "https://other.example")]
    [InlineData("resource", "urn:storyteller:2s.platform:API")]
    public async Task Token_AnotherAudienceOrResource_IsInvalidTarget(string name, string value)
    {
        var body = Form(TokenParameters(("audience", Audience), (name, value)));

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_target", "The audience or resource is not this API.");
        _exchange.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Token_EmptyValues_CountAsAbsent()
    {
        // An empty duplicate is not a second value, and an empty scope or requested type falls back to the defaults.
        var body = Form(TokenParameters()) + "&client_id=&scope=&requested_token_type=&audience=";

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
        var request = _exchange.Requests.ShouldHaveSingleItem();
        request.MachineId.ShouldBe(MachineId);
        request.Scopes.ShouldBeNull();
        request.RequestedTokenType.ShouldBe(OAuthTokenExchange.TokenTypes.AccessToken);
    }

    [Theory]
    [InlineData("grant_type")]
    [InlineData("subject_token")]
    [InlineData("subject_token_type")]
    [InlineData("client_id")]
    public async Task Token_MissingOrEmptyRequiredParameter_IsInvalidRequest(string name)
    {
        var parameters = TokenParameters().Select(parameter => parameter.Name == name ? (parameter.Name, string.Empty) : parameter).ToArray();

        var response = await Http.PostMachineToken(TokenRequest(Form(parameters)), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", $"The parameter {name} is missing.");
        _exchange.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Token_OtherGrantType_IsUnsupportedGrantType()
    {
        var parameters = TokenParameters().Select(parameter => parameter.Name == "grant_type" ? (parameter.Name, "client_credentials") : parameter).ToArray();

        var response = await Http.PostMachineToken(TokenRequest(Form(parameters)), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "unsupported_grant_type", "Only the token exchange grant type is supported.");
    }

    // The scope parameter carries scope strings (spec 1.2). The endpoint hands them over as they are; the exchange
    // decides which of them the machine was created with.
    [Theory]
    [InlineData("Annotation.Write")]
    [InlineData("Secrets.Read Secrets.Write")]
    [InlineData("Configuration.Transfer Schema.Write Template.Write Annotation.Manage KeyValue.Manage")]
    public async Task Token_ScopeStrings_AreHandedOverAsTheyAre(string scope)
    {
        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters(("scope", scope)))), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
        _exchange.Requests.ShouldHaveSingleItem().Scopes.ShouldBe(scope.Split(' '));
    }

    // The token answers with the scope strings the exchange granted: all 11 for a machine created with every scope.
    [Fact]
    public async Task Token_Response_NamesTheGrantedScopeStrings()
    {
        _exchange.Result = FederatedTokenExchangeResult.Success(
            "storyteller-token",
            OAuthTokenExchange.TokenTypes.AccessToken,
            900,
            string.Join(' ', MachineScopes.ToScopeStrings(MachineScopes.All)));

        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters())), Org, Project);

        (await ReadAsync(response)).Body.GetProperty("scope").GetString().ShouldBe(
            "Annotation.Read Annotation.Write Configuration.Read Configuration.Write Secrets.Read Secrets.Write "
            + "Configuration.Transfer Schema.Write Template.Write Annotation.Manage KeyValue.Manage");
    }

    [Theory]
    [InlineData(OAuthTokenExchange.TokenTypes.Jwt)]
    [InlineData(OAuthTokenExchange.TokenTypes.IdToken)]
    [InlineData(OAuthTokenExchange.TokenTypes.AccessToken)]
    public async Task Token_SupportedSubjectTokenTypes_AreAccepted(string type)
    {
        var parameters = TokenParameters().Select(parameter => parameter.Name == "subject_token_type" ? (parameter.Name, type) : parameter).ToArray();

        var response = await Http.PostMachineToken(TokenRequest(Form(parameters)), Org, Project);

        (await ReadAsync(response)).Status.ShouldBe(HttpStatusCode.OK);
        _exchange.Requests.ShouldHaveSingleItem().SubjectTokenType.ShouldBe(type);
    }

    [Fact]
    public async Task Token_OtherSubjectTokenType_IsInvalidRequest()
    {
        var parameters = TokenParameters().Select(parameter => parameter.Name == "subject_token_type" ? (parameter.Name, "urn:ietf:params:oauth:token-type:saml2") : parameter).ToArray();

        var response = await Http.PostMachineToken(TokenRequest(Form(parameters)), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "The subject token type is not supported.");
    }

    [Theory]
    [InlineData("actor_token")]
    [InlineData("actor_token_type")]
    public async Task Token_ActorToken_IsInvalidRequest(string name)
    {
        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters((name, "x")))), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "Actor tokens are not supported.");
    }

    [Fact]
    public async Task Token_OtherRequestedTokenType_IsInvalidRequest()
    {
        var body = Form(TokenParameters(("requested_token_type", OAuthTokenExchange.TokenTypes.IdToken)));

        var response = await Http.PostMachineToken(TokenRequest(body), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "The requested token type is not supported.");
    }

    [Theory]
    [InlineData("Annotation.Read  Configuration.Read")]
    [InlineData(" Annotation.Read")]
    [InlineData("Annotation.Read\"")]
    [InlineData("Annotation\\Read")]
    [InlineData("Annotation.Read\tConfiguration.Read")]
    public async Task Token_MalformedScope_IsInvalidScope(string scope)
    {
        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters(("scope", scope)))), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_scope", "The parameter scope is malformed.");
        _exchange.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Token_RequestWithAuthorization_IsInvalidRequest()
    {
        var request = TokenRequest(Form(TokenParameters()), headers: new Dictionary<string, string> { ["Authorization"] = "Bearer eyJ.x.y" });

        var response = await Http.PostMachineToken(request, Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "The token request must not carry an Authorization header.");
    }

    // Token endpoint: results of the exchange
    [Fact]
    public async Task Token_RefusedSubjectToken_IsTheOpaqueInvalidRequest()
    {
        _exchange.Result = FederatedTokenExchangeResult.NotAccepted();

        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters())), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_request", "The subject token is not accepted for this machine.");
        Header(response, "Cache-Control").ShouldBe("no-store");
        Header(response, "Pragma").ShouldBe("no-cache");
    }

    [Fact]
    public async Task Token_ScopeBeyondTheMachine_IsInvalidScope()
    {
        _exchange.Result = FederatedTokenExchangeResult.Failure(OAuthTokenExchange.Errors.InvalidScope, "The requested scope exceeds the scopes of the machine.");

        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters(("scope", "Secrets.Read")))), Org, Project);

        await ShouldBeOAuthErrorAsync(response, "invalid_scope", "The requested scope exceeds the scopes of the machine.");
    }

    [Fact]
    public async Task Token_KeysUnavailable_IsServiceUnavailableWithRetryAfter()
    {
        _exchange.Result = FederatedTokenExchangeResult.Unavailable();

        var response = await Http.PostMachineToken(TokenRequest(Form(TokenParameters())), Org, Project);

        var (status, body) = await ReadAsync(response);
        status.ShouldBe(HttpStatusCode.ServiceUnavailable);
        body.GetProperty("error").GetString().ShouldBe("temporarily_unavailable");
        body.GetProperty("error_description").GetString().ShouldBe("The keys of the trusted issuer could not be retrieved.");
        Header(response, "Retry-After").ShouldBe("5");
        Header(response, "Content-Type").ShouldBe("application/json; charset=utf-8");
        Header(response, "Cache-Control").ShouldBe("no-store");
    }

    // Trusted issuers
    [Fact]
    public async Task GetIssuers_ReturnsTheIssuersOfTheProject()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        await _issuers.SetAsync(Org, "other", GitHub("elsewhere"), AccessCaller.System);

        var result = await Http.GetFederatedIssuers(UserRequest(), Org, Project);

        var issuers = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<FederatedIssuer>>();
        issuers.ShouldNotBeNull();
        issuers.Select(issuer => issuer.Name).ShouldBe(["github"]);
    }

    [Fact]
    public async Task GetIssuer_KnownAndUnknown()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);

        (await Http.GetFederatedIssuer(UserRequest(), Org, Project, "github")).ShouldBeOfType<OkObjectResult>().Value.ShouldBe(GitHub());
        (await Http.GetFederatedIssuer(UserRequest(), Org, Project, "gitlab")).ShouldBeOfType<NotFoundResult>();
        (await Http.GetFederatedIssuer(UserRequest(), Org, Project, "Not_A_Name")).ShouldBeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task PutIssuer_CreatesIt_TheRouteNameWins()
    {
        var result = await Http.PutFederatedIssuer(IssuerRequest(GitHub("from-body")), Org, Project, "github");

        ShouldBeIssuer(result.ShouldBeOfType<OkObjectResult>().Value, GitHub());
        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), GitHub());
        (await _issuers.GetAsync(Org, Project, "from-body")).ShouldBeNull();
        _access.Calls.ShouldContain($"using:{Org}/{Project}/github");
    }

    [Fact]
    public async Task PutIssuer_NotValid_IsBadRequestAndNotStored()
    {
        var issuer = GitHub() with { Issuer = "http://token.actions.githubusercontent.com" };

        var result = await Http.PutFederatedIssuer(IssuerRequest(issuer), Org, Project, "github");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        error.Message.ShouldContain("cannot be discovered");
        (await _issuers.ListAsync(Org, Project)).ShouldBeEmpty();
    }

    // 86,700: an Azure managed identity's token (24 hours, iat five minutes back); 90,000: the bound.
    [Theory]
    [InlineData(86700)]
    [InlineData(90000)]
    public async Task PutIssuer_LifetimeUpToTheBound_IsStored(int seconds)
    {
        var issuer = GitHub() with { MaxTokenLifetimeSeconds = seconds };

        var result = await Http.PutFederatedIssuer(IssuerRequest(issuer), Org, Project, "github");

        ShouldBeIssuer(result.ShouldBeOfType<OkObjectResult>().Value, issuer);
        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), issuer);
    }

    [Fact]
    public async Task PutIssuer_LifetimeAboveTheBound_IsBadRequestAndNotStored()
    {
        var issuer = GitHub() with { MaxTokenLifetimeSeconds = 90001 };

        var result = await Http.PutFederatedIssuer(IssuerRequest(issuer), Org, Project, "github");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        error.Message.ShouldBe("The maximum token lifetime must be between 60 and 90000 seconds.");
        (await _issuers.ListAsync(Org, Project)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Upper")]
    [InlineData("-github")]
    public async Task PutIssuer_InvalidRouteName_IsBadRequest(string name)
    {
        var result = await Http.PutFederatedIssuer(IssuerRequest(GitHub()), Org, Project, name);

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
    }

    [Fact]
    public async Task PutIssuer_WithoutABody_IsBadRequest()
    {
        var result = await Http.PutFederatedIssuer(IssuerRequest(null), Org, Project, "github");

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe("The issuer is required.");
    }

    // The worker's [FromBody] binding fails these bodies with an exception before the function runs (500); the
    // handler reads its body itself, so they reach the validation.
    [Theory]
    [InlineData("")]
    [InlineData(" \r\n")]
    [InlineData("null")]
    public async Task PutIssuer_WithAnEmptyOrNullBody_IsBadRequest(string body)
    {
        var result = await Http.PutFederatedIssuer(RawRequest(body), Org, Project, "github");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("The issuer is required.");
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
    }

    [Theory]
    [InlineData("{", "The request body is not a trusted issuer")]
    [InlineData("[1, 2]", "The request body is not a trusted issuer")]
    [InlineData("{ \"Name\": \"github\", \"Issuer\": \"https://token.actions.githubusercontent.com\", \"KeySource\": \"Telepathy\" }", "The request body is not a trusted issuer (at $.KeySource).")]
    public async Task PutIssuer_WithABodyThatIsNotAnIssuer_IsBadRequestAndNotStored(string body, string message)
    {
        var result = await Http.PutFederatedIssuer(RawRequest(body), Org, Project, "github");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldStartWith(message);
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        (await _issuers.ListAsync(Org, Project)).ShouldBeEmpty();
    }

    [Fact]
    public async Task PutIssuer_ReadsTheApiJson_WithEnumNamesAndAnyCase()
    {
        const string body = """
            { "issuer": "https://token.actions.githubusercontent.com", "KeySource": "Discovery",
              "RequiredClaims": { "repository_owner_id": [ "123456" ] }, }
            """;

        var result = await Http.PutFederatedIssuer(RawRequest(body), Org, Project, "github");

        ShouldBeIssuer(result.ShouldBeOfType<OkObjectResult>().Value, GitHub());
    }

    [Fact]
    public async Task PutIssuer_ChangingTheIssuerOfAnExistingOne_IsBadRequest()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        var changed = GitHub() with { Issuer = $"{GitHubIssuer}/acme" };

        var result = await Http.PutFederatedIssuer(IssuerRequest(changed), Org, Project, "github");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe(FederationValidation.IssuerImmutableMessage);
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        (await _issuers.GetAsync(Org, Project, "github")).ShouldBe(GitHub());
    }

    // A new sign-in cannot make the change of the Issuer valid: 400 before the step-up.
    [Fact]
    public async Task PutIssuer_ChangingTheIssuer_WithAStaleSignIn_IsBadRequestBeforeTheStepUp()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        var changed = GitHub() with { Issuer = $"{GitHubIssuer}/acme" };

        var result = await Http.PutFederatedIssuer(IssuerRequest(changed).WithSignIn(TestRequests.StaleSignIn), Org, Project, "github");

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe(FederationValidation.IssuerImmutableMessage);
        (await _issuers.GetAsync(Org, Project, "github")).ShouldBe(GitHub());
    }

    [Fact]
    public async Task PutIssuer_ExistingOne_ChangesEverythingButTheIssuer()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));
        var changed = GitHub() with { Description = "CI", MaxTokenLifetimeSeconds = 600 };

        var result = await Http.PutFederatedIssuer(IssuerRequest(changed), Org, Project, "github");

        ShouldBeIssuer(result.ShouldBeOfType<OkObjectResult>().Value, changed);
        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), changed);

        // Rules of the issuer itself are no reason for a conflict; only a re-created name is.
        _access.Calls.ShouldNotContain(call => call.StartsWith("using:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PutIssuer_RecreatingANameRulesStillReference_IsConflict()
    {
        _access.Add(Org, Project, FederatedMachine(Rule()));

        var result = await Http.PutFederatedIssuer(IssuerRequest(GitHub()), Org, Project, "github");

        var conflict = result.ShouldBeOfType<ObjectResult>();
        conflict.StatusCode.ShouldBe((int)HttpStatusCode.Conflict);
        var error = conflict.Value.ShouldBeOfType<ErrorResponse>();
        error.ErrorCode.ShouldBe(ErrorCodes.FederatedIssuerInUse);
        error.Message.ShouldContain(MachineId);
        error.Message.ShouldNotContain("and maybe more");
        (await _issuers.ListAsync(Org, Project)).ShouldBeEmpty();
    }

    [Fact]
    public async Task PutIssuer_Conflict_NamesAtMostTenMachines()
    {
        for (var index = 0; index < 12; index++)
        {
            _access.Add(Org, Project, FederatedMachine(Rule()) with { Id = $"00000000-0000-0000-0000-0000000000{index:D2}" });
        }

        var result = await Http.PutFederatedIssuer(IssuerRequest(GitHub()), Org, Project, "github");

        var error = result.ShouldBeOfType<ObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.Split("00000000-0000-0000-0000-").Length.ShouldBe(FederationHttp.MaxMachinesNamedInConflict + 1);
        error.Message.ShouldContain("and maybe more");
    }

    [Fact]
    public async Task PutIssuer_TheIssuerNumber21_IsBadRequest()
    {
        for (var index = 0; index < FederationValidation.MaxIssuersPerProject; index++)
        {
            await _issuers.SetAsync(Org, Project, Custom($"issuer-{index:D2}"), AccessCaller.System);
        }

        var result = await Http.PutFederatedIssuer(IssuerRequest(GitHub()), Org, Project, "github");

        var badRequest = result.ShouldBeOfType<ObjectResult>();
        badRequest.StatusCode.ShouldBe((int)HttpStatusCode.BadRequest);
        var error = badRequest.Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe(FederationValidation.TooManyIssuersMessage);
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        (await _issuers.ListAsync(Org, Project)).Count.ShouldBe(FederationValidation.MaxIssuersPerProject);
    }

    [Fact]
    public async Task DeleteIssuer_ExistingAndUnknown()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);

        (await Http.DeleteFederatedIssuer(UserRequest(), Org, Project, "github")).ShouldBeOfType<OkResult>();
        (await Http.DeleteFederatedIssuer(UserRequest(), Org, Project, "github")).ShouldBeOfType<NotFoundResult>();
        (await _issuers.ListAsync(Org, Project)).ShouldBeEmpty();
    }

    // The access audit records who created, changed and deleted a trusted issuer, and the request it came with.
    [Fact]
    public async Task PutAndDeleteIssuer_PassTheAccessCallerToTheStore()
    {
        (await Http.PutFederatedIssuer(IssuerRequest(GitHub()), Org, Project, "github")).ShouldBeOfType<OkObjectResult>();
        (await Http.DeleteFederatedIssuer(UserRequest(method: "DELETE"), Org, Project, "github")).ShouldBeOfType<OkResult>();

        _issuerWrites.Writes.Select(write => write.Call).ShouldBe([$"create:{Org}/{Project}/github", $"delete:{Org}/{Project}/github"]);
        _issuerWrites.Writes[0].Caller.ShouldBeUserCaller();
        _issuerWrites.Writes[1].Caller.ShouldBeUserCaller();
    }

    [Fact]
    public async Task DeleteIssuer_WhileRulesReferenceIt_IsAllowed()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));

        (await Http.DeleteFederatedIssuer(UserRequest(), Org, Project, "github")).ShouldBeOfType<OkResult>();
    }

    // New keys for an issuer that rules name hand the tokens of those machines, Secrets machines included, to whoever
    // holds the keys: an actor under NoSecretReveal may not replace an issuer, in every build. Creating one (a name no
    // rules reference) and the delete (the kill switch) stay open.
    [Fact]
    public async Task PutIssuer_ReplacingAnExistingIssuer_ThroughARestrictedActor_IsActorRestrictedAndNotStored()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()) with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] });

        var exception = await Should.ThrowAsync<AccessDeniedException>(
            () => Http.PutFederatedIssuer(RestrictedActorIssuerRequest(Rekeyed()), Org, Project, "github"));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), GitHub());
    }

    // Replacing an issuer and new federation rules hand machine tokens to other workloads: they need a recent sign-in
    // (Auth:StepUp), in every build; creating a new issuer does not (424-264).
    [Fact]
    public async Task ReplaceIssuerAndRules_WithAStaleSignIn_RequireAStepUp_NewIssuerDoesNot()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => Http.PutFederatedIssuer(IssuerRequest(Rekeyed()).WithSignIn(TestRequests.StaleSignIn), Org, Project, "github"));
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => Http.PutMachineFederationRules(RulesRequest([Rule("repo:acme/app:ref:refs/heads/*")]).WithSignIn(TestRequests.StaleSignIn), Org, Project, MachineId));

        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), GitHub());
        _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));

        var created = await Http.PutFederatedIssuer(IssuerRequest(GitHub("gitlab")).WithSignIn(TestRequests.StaleSignIn), Org, Project, "gitlab");
        created.ShouldBeOfType<OkObjectResult>();
    }

    // An issuer that appears between the handler's read and its write is not replaced without the step-up: the create of
    // a name the handler found free never replaces.
    [Fact]
    public async Task PutIssuer_ThatAppearsAfterTheRead_IsNotReplacedWithoutAStepUp()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        var http = new FederationHttp(_access, new MissingOnRead(_issuers), _exchange, Options.Create(_options), FunctionTestDoubles.ApiJsonOptions, NullLogger<FederationHttp>.Instance);

        await Should.ThrowAsync<ConflictException>(
            () => http.PutFederatedIssuer(IssuerRequest(Rekeyed()).WithSignIn(TestRequests.StaleSignIn), Org, Project, "github"));

        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), GitHub());
    }

    // An issuer deleted between the handler's read and its write is not created again by the replace: that would skip the
    // check of the rules a deleted issuer leaves behind.
    [Fact]
    public async Task PutIssuer_DeletedAfterTheRead_IsAConflictAndNotCreatedAgain()
    {
        _access.Add(Org, Project, FederatedMachine(Rule()));
        var http = new FederationHttp(_access, new FoundOnRead(_issuers, GitHub()), _exchange, Options.Create(_options), FunctionTestDoubles.ApiJsonOptions, NullLogger<FederationHttp>.Instance);

        await Should.ThrowAsync<ConflictException>(() => http.PutFederatedIssuer(IssuerRequest(Rekeyed()), Org, Project, "github"));

        (await _issuers.GetAsync(Org, Project, "github")).ShouldBeNull();
    }

    // A replace goes to the replace-only write of the store, a create to the create-only one.
    [Fact]
    public async Task PutIssuer_ReplacesAnExistingOneThroughTheReplaceOnlyWrite()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);

        (await Http.PutFederatedIssuer(IssuerRequest(GitHub() with { Description = "CI" }), Org, Project, "github")).ShouldBeOfType<OkObjectResult>();

        _issuerWrites.Writes.Select(write => write.Call).ShouldBe([$"replace:{Org}/{Project}/github"]);
    }

    [Fact]
    public async Task PutIssuer_NewIssuer_ThroughARestrictedActor_IsStored()
    {
        var result = await Http.PutFederatedIssuer(RestrictedActorIssuerRequest(GitHub()), Org, Project, "github");

        ShouldBeIssuer(result.ShouldBeOfType<OkObjectResult>().Value, GitHub());
        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), GitHub());
    }

    [Fact]
    public async Task DeleteIssuer_ThroughARestrictedActor_IsDeleted()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()) with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] });

        (await Http.DeleteFederatedIssuer(RestrictedActor(UserRequest(method: "DELETE")), Org, Project, "github")).ShouldBeOfType<OkResult>();
        (await _issuers.ListAsync(Org, Project)).ShouldBeEmpty();
    }

    [Fact]
    public async Task PutIssuer_ReplacingAnExistingIssuer_ThroughAnActorThatAllowsSecrets_IsStored()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()) with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] });
        var request = IssuerRequest(Rekeyed());
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedActor] = TestRequests.ActorId;
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedRestrictions] = Array.Empty<string>();

        var result = await Http.PutFederatedIssuer(request, Org, Project, "github");

        ShouldBeIssuer(result.ShouldBeOfType<OkObjectResult>().Value, Rekeyed());
        ShouldBeIssuer(await _issuers.GetAsync(Org, Project, "github"), Rekeyed());
    }

    [Theory]
    [InlineData(AccountRole.Reader, false, false)]
    [InlineData(AccountRole.Contributor, true, false)]
    [InlineData(AccountRole.ContributorWithSecrets, true, false)]
    [InlineData(AccountRole.Administrator, true, true)]
    [InlineData(AccountRole.Owner, true, true)]
    public async Task IssuerRoutes_ReadByContributors_WrittenByAdministrators(AccountRole role, bool canRead, bool canWrite)
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Role = role;

        await ShouldBeAllowedAsync(() => Http.GetFederatedIssuers(UserRequest(), Org, Project), canRead);
        await ShouldBeAllowedAsync(() => Http.GetFederatedIssuer(UserRequest(), Org, Project, "github"), canRead);
        await ShouldBeAllowedAsync(() => Http.PutFederatedIssuer(IssuerRequest(GitHub() with { Description = "x" }), Org, Project, "github"), canWrite);
        await ShouldBeAllowedAsync(() => Http.DeleteFederatedIssuer(UserRequest(), Org, Project, "github"), canWrite);
    }

    // The issuers and the rules are managed by users (spec 7.4): a machine is refused in every build, also a federated
    // one whose token carries every scope and User.Impersonation, before a role, a machine or an issuer is read.
    [Fact]
    public async Task IssuerAndRulesRoutes_Machine_IsAccessDeniedInEveryBuild()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()) with { Scopes = MachineScopes.All });

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Http.GetFederatedIssuers(MachineRequest(), Org, Project));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Http.GetFederatedIssuer(MachineRequest(), Org, Project, "github"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Http.PutFederatedIssuer(MachineRequest(GitHub() with { Description = "x" }), Org, Project, "github"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Http.DeleteFederatedIssuer(MachineRequest(), Org, Project, "github"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Http.PutMachineFederationRules(MachineRequest(new[] { Rule("repo:acme/app:environment:prod") }), Org, Project, MachineId));

        _access.Calls.ShouldBeEmpty();
        (await _issuers.GetAsync(Org, Project, "github")).ShouldBe(GitHub());
        _access.Find(Org, Project, MachineId)!.FederationRules.ShouldBe([Rule()]);
    }

    // Data scopes in a user token do not stand in for User.Impersonation: 401 in Release builds. Debug builds (DEV_AUTH)
    // skip the check.
    [Fact]
    public async Task IssuerRoutes_TokenThatDoesNotActForAUser_IsUnauthorized()
    {
        if (DevAuth)
        {
            return;
        }

        var exception = await Should.ThrowAsync<SecurityTokenException>(() => Http.GetFederatedIssuers(UserOnlyRoutes.NotActingForAUser(), Org, Project));

        exception.Message.ShouldBe(UserOnlyRoutes.NotActingForAUserMessage);
        _access.Calls.ShouldBeEmpty();
    }

    // Federation rules
    [Fact]
    public async Task PutRules_ReplacesTheRulesAndReturnsTheTokenEndpoint()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));
        var rules = new List<FederationRule> { Rule("repo:acme/app:environment:prod"), Rule("repo:acme/app:ref:refs/heads/*") };

        var result = await Http.PutMachineFederationRules(RulesRequest(rules), Org, Project, MachineId);

        var machine = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>();
        machine.FederationRules.ShouldBe(rules);
        machine.TokenEndpoint.ShouldBe("https://api.example/api/v1/org1/proj1/access/token");
        _access.Find(Org, Project, MachineId)!.FederationRules.ShouldBe(rules);
    }

    [Fact]
    public async Task PutRules_PassesTheAccessCaller()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));

        (await Http.PutMachineFederationRules(RulesRequest([Rule("repo:acme/app:environment:prod")]), Org, Project, MachineId)).ShouldBeOfType<OkObjectResult>();

        _access.Callers.ShouldHaveSingleItem().ShouldBeUserCaller();
    }

    [Fact]
    public async Task PutRules_RuleOfAnUnknownIssuer_IsBadRequestAndNotStored()
    {
        _access.Add(Org, Project, FederatedMachine(Rule()));

        var result = await Http.PutMachineFederationRules(RulesRequest([Rule() with { Issuer = "gitlab" }]), Org, Project, MachineId);

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("Rule 1: the trusted issuer 'gitlab' doesn't exist in the project.");
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PutRules_UnsafeRule_IsBadRequest()
    {
        await _issuers.SetAsync(Org, Project, GitHub() with { RequiredClaims = null }, AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));

        var result = await Http.PutMachineFederationRules(RulesRequest([Rule()]), Org, Project, MachineId);

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldStartWith("Rule 1:");
    }

    [Fact]
    public async Task PutRules_NoRules_IsBadRequest()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);

        (await Http.PutMachineFederationRules(RulesRequest(null), Org, Project, MachineId)).ShouldBeOfType<BadRequestObjectResult>();
        (await Http.PutMachineFederationRules(RulesRequest([]), Org, Project, MachineId)).ShouldBeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    public async Task PutRules_WithAnEmptyOrNullBody_IsBadRequest(string body)
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));

        var result = await Http.PutMachineFederationRules(RawRequest(body), Org, Project, MachineId);

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldBe("A Federated machine needs at least one federation rule.");
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[ { \"Issuer\": 42 } ]")]
    public async Task PutRules_WithABodyThatIsNotAListOfRules_IsBadRequest(string body)
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));

        var result = await Http.PutMachineFederationRules(RawRequest(body), Org, Project, MachineId);

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.Message.ShouldStartWith("The request body is not a list of federation rules");
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidFederation);
        _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PutRules_UnknownMachine_IsNotFound()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);

        var result = await Http.PutMachineFederationRules(RulesRequest([Rule()]), Org, Project, MachineId);

        result.ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe((int)HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PutRules_MachineOfAnotherKind_IsBadRequest()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine() with { CredentialKind = MachineCredentialKind.ApiKey, FederationRules = null });

        var result = await Http.PutMachineFederationRules(RulesRequest([Rule()]), Org, Project, MachineId);

        var badRequest = result.ShouldBeOfType<ObjectResult>();
        badRequest.StatusCode.ShouldBe((int)HttpStatusCode.BadRequest);
        badRequest.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.MachineNotFederated);
    }

    // A missing machine or one of another kind is refused before the step-up, which a new sign-in cannot change.
    [Fact]
    public async Task PutRules_UnknownMachineOrAnotherKind_WithAStaleSignIn_IsRefusedBeforeTheStepUp()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);

        var missing = await Http.PutMachineFederationRules(RulesRequest([Rule()]).WithSignIn(TestRequests.StaleSignIn), Org, Project, MachineId);
        missing.ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe((int)HttpStatusCode.NotFound);

        _access.Add(Org, Project, FederatedMachine() with { CredentialKind = MachineCredentialKind.ApiKey, FederationRules = null });
        var apiKey = await Http.PutMachineFederationRules(RulesRequest([Rule()]).WithSignIn(TestRequests.StaleSignIn), Org, Project, MachineId);
        var badRequest = apiKey.ShouldBeOfType<ObjectResult>();
        badRequest.StatusCode.ShouldBe((int)HttpStatusCode.BadRequest);
        badRequest.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.MachineNotFederated);

        _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));
    }

    // Also the ids of the other documents of the machines' partition (certificate records, shared certificates, access
    // audit records): refused before the machine is read or its rules are written (424-115).
    [Theory]
    [InlineData("../other")]
    [MemberData(nameof(AccessPartitionDocumentIds.All), MemberType = typeof(AccessPartitionDocumentIds))]
    public async Task PutRules_InvalidMachineId_IsBadRequest(string id)
    {
        var result = await Http.PutMachineFederationRules(RulesRequest([Rule()]), Org, Project, id);

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe(Definitions.Errors.InvalidMachineId);
        _access.Calls.ShouldNotContain(call => call.StartsWith("get:", StringComparison.Ordinal) || call.StartsWith("rules:", StringComparison.Ordinal));
    }

    // The rules decide which workload gets the tokens of the machine, and with them its scopes, so replacing them needs
    // the role the stored scopes need (spec 4): Contributor for runtime scopes, ContributorWithSecrets for a secrets
    // scope, Administrator for a management scope. Below Contributor the route itself refuses. The scopes stay as they
    // are. Debug builds (DEV_AUTH) skip the role checks of users, so there every replacement passes.
    [Theory]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead }, AccountRole.Reader, AccountRole.Contributor)]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead }, AccountRole.Contributor, AccountRole.Contributor)]
    [InlineData(new[] { MachineScope.ConfigurationRead, MachineScope.SecretsRead }, AccountRole.Contributor, AccountRole.ContributorWithSecrets)]
    [InlineData(new[] { MachineScope.ConfigurationRead, MachineScope.SecretsRead }, AccountRole.ContributorWithSecrets, AccountRole.ContributorWithSecrets)]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead, MachineScope.ConfigurationTransfer }, AccountRole.ContributorWithSecrets, AccountRole.Administrator)]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead, MachineScope.ConfigurationTransfer }, AccountRole.Administrator, AccountRole.Administrator)]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.AnnotationWrite, MachineScope.SecretsRead, MachineScope.SecretsWrite, MachineScope.AnnotationManage }, AccountRole.ContributorWithSecrets, AccountRole.Administrator)]
    [InlineData(new[] { MachineScope.AnnotationRead, MachineScope.AnnotationWrite, MachineScope.SecretsRead, MachineScope.SecretsWrite, MachineScope.AnnotationManage }, AccountRole.Owner, AccountRole.Administrator)]
    public async Task PutRules_TheStoredScopes_NeedTheRoleOfTheirHighestGroup(MachineScope[] stored, AccountRole role, AccountRole needed)
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()) with { Scopes = stored });
        _access.Role = role;
        var replace = () => Http.PutMachineFederationRules(RulesRequest([Rule("repo:acme/app:environment:prod")]), Org, Project, MachineId);

        if (role >= needed || DevAuth)
        {
            (await replace()).ShouldBeOfType<OkObjectResult>();
            _access.Find(Org, Project, MachineId)!.FederationRules!.Single().Subject.ShouldBe("repo:acme/app:environment:prod");
        }
        else
        {
            var exception = await Should.ThrowAsync<AccessDeniedException>(replace);

            exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
            exception.Message.ShouldBe($"No {(role < AccountRole.Contributor ? AccountRole.Contributor : needed):G} access to 'org1.proj1'.");
            _access.Find(Org, Project, MachineId)!.FederationRules!.Single().Subject.ShouldBe(Rule().Subject);
            _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));
        }

        _access.Find(Org, Project, MachineId)!.Scopes.ShouldBe(stored);
    }

    // An actor under NoSecretReveal may not hand the tokens of a machine with a Secrets scope to a workload of its choosing,
    // in every build, before the body is read; the rules of a machine without one may be replaced.
    [Fact]
    public async Task PutRules_OfASecretsMachine_ThroughARestrictedActor_IsActorRestrictedAndNotStored()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()) with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] });
        _access.Role = AccountRole.ContributorWithSecrets;

        var exception = await Should.ThrowAsync<AccessDeniedException>(
            () => Http.PutMachineFederationRules(RestrictedActorRulesRequest([Rule("repo:attacker/app:ref:refs/heads/main")]), Org, Project, MachineId));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        _access.Find(Org, Project, MachineId)!.FederationRules!.Single().Subject.ShouldBe(Rule().Subject);
        _access.Calls.ShouldNotContain(call => call.StartsWith("rules:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PutRules_OfAMachineWithoutASecretsScope_ThroughARestrictedActor_AreReplaced()
    {
        await _issuers.SetAsync(Org, Project, GitHub(), AccessCaller.System);
        _access.Add(Org, Project, FederatedMachine(Rule()));
        _access.Role = AccountRole.ContributorWithSecrets;

        var result = await Http.PutMachineFederationRules(RestrictedActorRulesRequest([Rule("repo:acme/app:environment:prod")]), Org, Project, MachineId);

        result.ShouldBeOfType<OkObjectResult>();
        _access.Find(Org, Project, MachineId)!.FederationRules!.Single().Subject.ShouldBe("repo:acme/app:environment:prod");
    }

    // Token endpoint URL
    [Fact]
    public void TokenEndpoint_WithoutPublicBaseUrl_IsTheRequestSchemeAndHost_NeverAForwardedHost()
    {
        var request = UserRequest("https://api.example:8443/api/v1/org1/proj1/access/machines", new Dictionary<string, string> { ["X-Forwarded-Host"] = "evil.example" });

        FederationHttp.GetTokenEndpoint(request, new FederationOptions(), Org, Project)
            .ShouldBe("https://api.example:8443/api/v1/org1/proj1/access/token");
    }

    [Theory]
    [InlineData("https://storyteller.example/api")]
    [InlineData("https://storyteller.example/api/")]
    public void TokenEndpoint_WithPublicBaseUrl_UsesIt(string publicBaseUrl)
    {
        FederationHttp.GetTokenEndpoint(UserRequest(), new FederationOptions { PublicBaseUrl = publicBaseUrl }, Org, Project)
            .ShouldBe("https://storyteller.example/api/v1/org1/proj1/access/token");
    }

    [Fact]
    public async Task MachineRoutes_SetTheTokenEndpointOfFederatedMachinesOnly()
    {
        var apiKeyMachine = FederatedMachine() with { Id = "6f1c2d3e-4a5b-4c6d-8e7f-901a2b3c4d5e", CredentialKind = MachineCredentialKind.ApiKey, FederationRules = null };
        _access.Add(Org, Project, FederatedMachine(Rule()));
        _access.Add(Org, Project, apiKeyMachine);
        _access.Created = FederatedMachine(Rule());
        var http = new AccessHttp(_access, FunctionTestDoubles.ApiJsonOptions, NullLogger<AccessHttp>.Instance, federationOptions: Options.Create(_options));
        const string expected = "https://api.example/api/v1/org1/proj1/access/token";
        var create = FunctionTestDoubles.ToJsonBody(new MachineAccessCreate { Organization = Org, Project = Project, Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead] });

        var created = await http.PostMachines(UserRequest(headers: FunctionTestDoubles.JsonContentType(), method: "POST", body: create), Org, Project);
        var federated = await http.GetMachine(UserRequest(), Org, Project, MachineId);
        var apiKey = await http.GetMachine(UserRequest(), Org, Project, apiKeyMachine.Id);
        var list = await http.GetMachines(UserRequest(), Org, Project);

        created.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().TokenEndpoint.ShouldBe(expected);
        federated.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().TokenEndpoint.ShouldBe(expected);
        apiKey.ShouldBeOfType<OkObjectResult>().Value.ShouldBeSameAs(apiKeyMachine);
        var machines = list.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IEnumerable<MachineAccess>>();
        machines.ShouldNotBeNull();
        machines.Select(machine => (machine.CredentialKind, machine.TokenEndpoint))
            .ShouldBe([(MachineCredentialKind.Federated, expected), (MachineCredentialKind.ApiKey, null)], ignoreOrder: true);
    }

    private static (string Name, string Value)[] TokenParameters(params (string Name, string Value)[] extra)
    {
        return
        [
            ("grant_type", OAuthTokenExchange.GrantType),
            ("subject_token", "eyJhbGciOiJSUzI1NiJ9.eyJpc3MiOiJ4In0.c2ln"),
            ("subject_token_type", OAuthTokenExchange.TokenTypes.Jwt),
            ("client_id", MachineId),
            .. extra,
        ];
    }

    private static string Form(IEnumerable<(string Name, string Value)> parameters)
    {
        return string.Join('&', parameters.Select(parameter => $"{Uri.EscapeDataString(parameter.Name)}={Uri.EscapeDataString(parameter.Value)}"));
    }

    private static TestHttpRequestData TokenRequest(string body, string? contentType = FormContentType, IDictionary<string, string>? headers = null)
    {
        var allHeaders = new Dictionary<string, string>(headers ?? new Dictionary<string, string>());

        if (contentType is not null)
        {
            allHeaders["Content-Type"] = contentType;
        }

        return CreateRequest(TokenUrl, allHeaders, "POST", Encoding.UTF8.GetBytes(body));
    }

    private static TestHttpRequestData UserRequest(
        string url = "https://api.example/api/v1/org1/proj1/access/issuers",
        IDictionary<string, string>? headers = null,
        string method = "GET",
        string? body = null)
    {
        var request = CreateRequest(url, headers, method, body is null ? null : Encoding.UTF8.GetBytes(body));
        request.FunctionContext.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim>
        {
            new("sub", "user-1"),
            new("scp", Scopes.User.Impersonation),
        };
        request.FunctionContext.Items[FunctionContextItemKeys.SignInRecency] = TestRequests.RecentSignIn;
        return request;
    }

    // A PUT of a user with the issuer as the API's JSON; null sends an empty body.
    private static TestHttpRequestData IssuerRequest(FederatedIssuer? issuer)
    {
        return RawRequest(issuer is null ? string.Empty : FunctionTestDoubles.ToJsonBody(issuer));
    }

    // A PUT of a user with the rules as the API's JSON; null sends an empty body.
    private static TestHttpRequestData RulesRequest(IEnumerable<FederationRule>? rules)
    {
        return RawRequest(rules is null ? string.Empty : FunctionTestDoubles.ToJsonBody(rules.ToList()));
    }

    // RulesRequest through the actor mcp under NoSecretReveal, as the bearer middleware leaves a Storyteller user token.
    private static TestHttpRequestData RestrictedActorRulesRequest(IEnumerable<FederationRule> rules)
    {
        var request = RulesRequest(rules);
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedActor] = TestRequests.ActorId;
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedRestrictions] = new[] { ActorRestrictions.NoSecretReveal };
        return request;
    }

    // IssuerRequest through the actor mcp under NoSecretReveal.
    private static TestHttpRequestData RestrictedActorIssuerRequest(FederatedIssuer issuer)
    {
        return RestrictedActor(IssuerRequest(issuer));
    }

    private static TestHttpRequestData RestrictedActor(TestHttpRequestData request)
    {
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedActor] = TestRequests.ActorId;
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedRestrictions] = new[] { ActorRestrictions.NoSecretReveal };
        return request;
    }

    private static TestHttpRequestData RawRequest(string body)
    {
        return UserRequest(headers: FunctionTestDoubles.JsonContentType(), method: "PUT", body: body);
    }

    // An issuer read from a request body is a copy, so its pins are other instances: compared by content.
    private static void ShouldBeIssuer(object? actual, FederatedIssuer expected)
    {
        var issuer = actual.ShouldBeOfType<FederatedIssuer>();
        JsonSerializer.Serialize(issuer).ShouldBe(JsonSerializer.Serialize(expected));
    }

    // A federated machine whose Storyteller token carries every scope and User.Impersonation, one roles claim each, as
    // the token validator emits them; a body goes as a PUT of the API's JSON.
    private static TestHttpRequestData MachineRequest(object? body = null)
    {
        var json = body is null ? null : Encoding.UTF8.GetBytes(FunctionTestDoubles.ToJsonBody(body));
        var request = json is null
            ? CreateRequest("https://api.example/api/v1/org1/proj1/access/issuers", null, "GET", null)
            : CreateRequest("https://api.example/api/v1/org1/proj1/access/issuers", FunctionTestDoubles.JsonContentType(), "PUT", json);
        var claims = new List<Claim> { new("sub", MachineId), new("roles", Scopes.User.Impersonation) };
        claims.AddRange(MachineScopes.ToScopeStrings(MachineScopes.All).Select(scope => new Claim("roles", scope)));
        request.FunctionContext.Items[FunctionContextItemKeys.CachedClaims] = claims;
        request.FunctionContext.Items[FunctionContextItemKeys.MachineIdentity] = MachineId;
        request.FunctionContext.Items[FunctionContextItemKeys.MachineCredentialKind] = MachineCredentialKind.Federated;
        return request;
    }

    private static TestHttpRequestData CreateRequest(string url, IDictionary<string, string>? headers, string method, byte[]? body)
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var context = new TestFunctionContext(services);
        var request = new TestHttpRequestData(context, headers, method, bodyBytes: body, url: new Uri(url));
        ((TestInvocationFeatures)context.Features).Set<IHttpRequestDataFeature>(new TestHttpRequestFeature(request));
        return request;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> ReadAsync(HttpResponseData response)
    {
        var body = response.Body;
        body.Position = 0;
        using var document = await JsonDocument.ParseAsync(body);
        return (response.StatusCode, document.RootElement.Clone());
    }

    private static async Task ShouldBeOAuthErrorAsync(HttpResponseData response, string error, string description)
    {
        var (status, body) = await ReadAsync(response);
        status.ShouldBe(HttpStatusCode.BadRequest);
        body.EnumerateObject().Select(property => property.Name).ShouldBe(["error", "error_description"], ignoreOrder: true);
        body.GetProperty("error").GetString().ShouldBe(error);
        body.GetProperty("error_description").GetString().ShouldBe(description);
        Header(response, "Content-Type").ShouldBe("application/json; charset=utf-8");
        Header(response, "Cache-Control").ShouldBe("no-store");
    }

    private static string Header(HttpResponseData response, string name)
    {
        return string.Join(", ", response.Headers.GetValues(name));
    }

    // Debug builds skip the role checks (DEV_AUTH), so there everything is allowed.
    private static async Task ShouldBeAllowedAsync(Func<Task<IActionResult>> call, bool allowed)
    {
        if (allowed || DevAuth)
        {
            var result = (await call()).ShouldBeAssignableTo<IStatusCodeActionResult>();
            result.ShouldNotBeNull();
            result.StatusCode.ShouldBe(StatusCodes.Status200OK);
        }
        else
        {
            await Should.ThrowAsync<AccessDeniedException>(call);
        }
    }

    // One instance of the pins, so copies of the issuer compare equal.
    private static FederatedIssuer GitHub(string name = "github")
    {
        return SharedGitHub with { Name = name };
    }

    // The same Issuer with other keys and without its pins.
    private static FederatedIssuer Rekeyed()
    {
        return GitHub() with { KeySource = FederatedIssuerKeySource.Jwks, Jwks = AttackerJwks, RequiredClaims = null };
    }

    private static FederatedIssuer Custom(string name)
    {
        return new FederatedIssuer { Name = name, Issuer = $"https://{name}.example" };
    }

    private static FederationRule Rule(string subject = "repo:acme/app:ref:refs/heads/main")
    {
        return new FederationRule { Issuer = "github", Audience = Audience, Subject = subject };
    }

    private static MachineAccess FederatedMachine(params FederationRule[] rules)
    {
        return new MachineAccess
        {
            Id = MachineId,
            ObjectId = MachineId,
            AccessKey = string.Empty,
            Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead],
            CredentialKind = MachineCredentialKind.Federated,
            FederationRules = rules,
        };
    }

    // The trusted issuers of an inner store, with every write the handlers make and its caller.
    private sealed class RecordingIssuerStore(IFederatedIssuerStore inner) : IFederatedIssuerStore
    {
        public List<(string Call, AccessCaller Caller)> Writes { get; } = [];

        public Task<IReadOnlyList<FederatedIssuer>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
            => inner.ListAsync(organization, project, cancellationToken);

        public Task<FederatedIssuer?> GetAsync(string organization, string project, string name, CancellationToken cancellationToken = default)
            => inner.GetAsync(organization, project, name, cancellationToken);

        public Task<FederatedIssuer> SetAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
        {
            Writes.Add(($"set:{organization}/{project}/{issuer.Name}", caller));
            return inner.SetAsync(organization, project, issuer, caller, cancellationToken);
        }

        public Task<FederatedIssuer> CreateAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
        {
            Writes.Add(($"create:{organization}/{project}/{issuer.Name}", caller));
            return inner.CreateAsync(organization, project, issuer, caller, cancellationToken);
        }

        public Task<FederatedIssuer> ReplaceAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
        {
            Writes.Add(($"replace:{organization}/{project}/{issuer.Name}", caller));
            return inner.ReplaceAsync(organization, project, issuer, caller, cancellationToken);
        }

        public Task<bool> DeleteAsync(string organization, string project, string name, AccessCaller caller, CancellationToken cancellationToken = default)
        {
            Writes.Add(($"delete:{organization}/{project}/{name}", caller));
            return inner.DeleteAsync(organization, project, name, caller, cancellationToken);
        }
    }

    // A store whose read finds an issuer the inner store does not have, as a read before a concurrent delete does.
    private sealed class FoundOnRead(IFederatedIssuerStore inner, FederatedIssuer found) : IFederatedIssuerStore
    {
        public Task<IReadOnlyList<FederatedIssuer>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
            => inner.ListAsync(organization, project, cancellationToken);

        public Task<FederatedIssuer?> GetAsync(string organization, string project, string name, CancellationToken cancellationToken = default)
            => Task.FromResult<FederatedIssuer?>(found with { Name = name });

        public Task<FederatedIssuer> SetAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.SetAsync(organization, project, issuer, caller, cancellationToken);

        public Task<FederatedIssuer> CreateAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.CreateAsync(organization, project, issuer, caller, cancellationToken);

        public Task<FederatedIssuer> ReplaceAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.ReplaceAsync(organization, project, issuer, caller, cancellationToken);

        public Task<bool> DeleteAsync(string organization, string project, string name, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.DeleteAsync(organization, project, name, caller, cancellationToken);
    }

    // A store whose read misses every issuer, as a read before a concurrent create does.
    private sealed class MissingOnRead(IFederatedIssuerStore inner) : IFederatedIssuerStore
    {
        public Task<IReadOnlyList<FederatedIssuer>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
            => inner.ListAsync(organization, project, cancellationToken);

        public Task<FederatedIssuer?> GetAsync(string organization, string project, string name, CancellationToken cancellationToken = default)
            => Task.FromResult<FederatedIssuer?>(null);

        public Task<FederatedIssuer> SetAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.SetAsync(organization, project, issuer, caller, cancellationToken);

        public Task<FederatedIssuer> CreateAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.CreateAsync(organization, project, issuer, caller, cancellationToken);

        public Task<FederatedIssuer> ReplaceAsync(string organization, string project, FederatedIssuer issuer, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.ReplaceAsync(organization, project, issuer, caller, cancellationToken);

        public Task<bool> DeleteAsync(string organization, string project, string name, AccessCaller caller, CancellationToken cancellationToken = default)
            => inner.DeleteAsync(organization, project, name, caller, cancellationToken);
    }
}
