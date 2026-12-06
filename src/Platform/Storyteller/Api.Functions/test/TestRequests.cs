using System.Security.Claims;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Security;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// Requests as the authentication middlewares leave them. A user token acts for a user (User.Impersonation) and carries
// no data scope: the role decides. A machine's credentials carry scope strings, one roles claim each, as
// MachineAuthenticationMiddleware emits them; the stored machine decides what they grant. A body goes as JSON, with its
// content type.
internal static class TestRequests
{
    public const string UserId = "user-1";

    public const string MachineId = "machine-1";

    // The project the credentials of TestRequests.Machine were issued for, by default.
    public const string MachineOrganization = "acme";

    public const string MachineProject = "billing";

    public const string ActorId = "mcp";

    // The id of a client app as a Client ID Metadata Document gives it: a URL, so it holds a ':'.
    public const string ClientId = "https://claude.ai/oauth/mcp-oauth-client-metadata";

    // The judgements of the bearer middleware (Auth:StepUp): every user request of these helpers has a recent sign-in, as
    // a fresh token gives, unless a test replaces it (WithSignIn).
    public static readonly SignInRecency RecentSignIn = new(IsRecent: true, StepUpOptions.DefaultMaxAge);

    public static readonly SignInRecency StaleSignIn = SignInRecency.Stale(StepUpOptions.DefaultMaxAge);

    public static TestHttpRequestData User(string method = "GET", string? body = null, IServiceProvider? services = null, string userId = UserId)
    {
        return UserCarrying([Scopes.User.Impersonation], method, body, services, userId);
    }

    // A user acting through an actor, as the bearer middleware leaves a Storyteller user token: the claims of User (the
    // name from the account), and the actor ActorId and its restrictions as items; NoSecretReveal unless others are given.
    // With a client, the client app of the subject token too (DelegatedClient), as a token with subject_client_id leaves it.
    public static TestHttpRequestData DelegatedUser(IReadOnlyList<string>? restrictions = null, string method = "GET", string? body = null, string? client = null)
    {
        var request = User(method, body);
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedActor] = ActorId;
        request.FunctionContext.Items[FunctionContextItemKeys.DelegatedRestrictions] = restrictions ?? [ActorRestrictions.NoSecretReveal];

        if (client is not null)
        {
            request.FunctionContext.Items[FunctionContextItemKeys.DelegatedClient] = client;
        }

        return request;
    }

    // A user token whose scp carries the given strings as they are: none, or data scopes next to User.Impersonation.
    public static TestHttpRequestData UserCarrying(
        IEnumerable<string> scopes,
        string method = "GET",
        string? body = null,
        IServiceProvider? services = null,
        string userId = UserId)
    {
        var (context, request) = Create(services, method, body);
        var claims = new List<Claim>
        {
            new("sub", userId),
            new("preferred_username", "ada@example.com"),
            new("name", "Ada"),
        };
        var scp = string.Join(' ', scopes);

        if (scp.Length > 0)
        {
            claims.Add(new Claim("scp", scp));
        }

        context.Items[FunctionContextItemKeys.CachedClaims] = claims;
        context.Items[FunctionContextItemKeys.SignInRecency] = RecentSignIn;
        return request;
    }

    // The request with another judgement of the sign-in; null removes it, as for a request that never passed the bearer
    // middleware (none in Debug builds, not recent in Release builds).
    public static TestHttpRequestData WithSignIn(this TestHttpRequestData request, SignInRecency? recency)
    {
        if (recency is null)
        {
            request.FunctionContext.Items.Remove(FunctionContextItemKeys.SignInRecency);
        }
        else
        {
            request.FunctionContext.Items[FunctionContextItemKeys.SignInRecency] = recency;
        }

        return request;
    }

    // Credentials that carry the given scopes; every scope by default, so the stored machine alone decides. They were
    // issued for organization.project (MachineCredentialScope), acme.billing by default; null for credentials that name
    // no project (a client-credentials token, or a machine identity without them, which is refused).
    public static TestHttpRequestData Machine(
        IEnumerable<MachineScope>? scopes = null,
        string method = "GET",
        string? body = null,
        IServiceProvider? services = null,
        string machineId = MachineId,
        MachineCredentialKind? credentialKind = null,
        bool mtls = false,
        string? organization = MachineOrganization,
        string? project = MachineProject)
    {
        return MachineCarrying(MachineScopes.ToScopeStrings(scopes ?? MachineScopes.All), method, body, services, machineId, credentialKind, mtls, organization, project);
    }

    // Credentials that carry the given strings as they are, also ones no machine scope names (an App. prefix, a stale
    // preset, User.Impersonation).
    public static TestHttpRequestData MachineCarrying(
        IEnumerable<string> roles,
        string method = "GET",
        string? body = null,
        IServiceProvider? services = null,
        string machineId = MachineId,
        MachineCredentialKind? credentialKind = null,
        bool mtls = false,
        string? organization = MachineOrganization,
        string? project = MachineProject)
    {
        var (context, request) = Create(services, method, body);
        var claims = new List<Claim> { new("sub", machineId) };
        claims.AddRange(roles.Select(role => new Claim("roles", role)));
        context.Items[FunctionContextItemKeys.CachedClaims] = claims;
        context.Items[FunctionContextItemKeys.MachineIdentity] = machineId;

        if (organization is not null)
        {
            context.Items[FunctionContextItemKeys.MachineOrganization] = organization;
        }

        if (project is not null)
        {
            context.Items[FunctionContextItemKeys.MachineProject] = project;
        }

        if (credentialKind is not null)
        {
            context.Items[FunctionContextItemKeys.MachineCredentialKind] = credentialKind.Value;
        }

        if (mtls)
        {
            context.Items[FunctionContextItemKeys.PresentingCertificateThumbprint] = "ABCD";
        }

        return request;
    }

    private static (TestFunctionContext Context, TestHttpRequestData Request) Create(IServiceProvider? services, string method, string? body)
    {
        var headers = body is null ? null : FunctionTestDoubles.JsonContentType();
        return FunctionTestDoubles.CreateRequest(services ?? new ServiceCollection().BuildServiceProvider(), headers, method, body);
    }
}
