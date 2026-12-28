using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using HttpRequestData = Microsoft.Azure.Functions.Worker.Http.HttpRequestData;

namespace _42.Platform.Storyteller.Api.Security;

// The outcome of GetSecretRightsAsync: the caller, and per direction whether a right of the machine was withheld
// because the project limits its secrets to other machines (KeyValuePolicy.SecretDeliveryKinds, here DeliveryKinds). A
// refusal names them only for a right the machine has: without the scope, no other credentials would help.
// IsReadWithheldByActor is the same for a user acting through an actor under NoSecretReveal: the role gives the read
// right and the actor withholds it. IsWriteWithheldByActor is the write right of a request that passed only by the
// person's write consent for a client app: no consent covers a secret; other actors keep the write right.
// IsReadWithheldByStepUp and IsWriteWithheldByStepUp are the rights the role gives a user whose sign-in is not recent
// (Auth:StepUp); the actor wins, because a new sign-in lifts neither. A user is never withheld by the delivery, a machine never
// by an actor or the step-up.
public sealed record SecretRights(KeyValueCaller Caller, bool IsReadWithheldByDelivery, bool IsWriteWithheldByDelivery)
{
    public const string WithheldHeader = "X-2S-Secrets-Withheld";

    // Only machines with a certificate get the secrets, or these and federated ones.
    public const string WithheldByMtls = "mtls-required";

    // Only federated machines get the secrets.
    public const string WithheldByFederation = "federation-required";

    public const string WithheldByActor = "actor-restricted";

    public const string WithheldByStepUp = "step-up-required";

    // The machines the project limits its secrets to; empty for a user.
    public IReadOnlyList<SecretDeliveryKind> DeliveryKinds { get; init; } = [];

    public bool IsReadWithheldByActor { get; init; }

    public bool IsWriteWithheldByActor { get; init; }

    public bool IsReadWithheldByStepUp { get; init; }

    public bool IsWriteWithheldByStepUp { get; init; }

    // The window of the step-up, for its refusal.
    public TimeSpan StepUpMaxAge { get; init; } = StepUpOptions.DefaultMaxAge;

    // The one reason a resolved read reports in WithheldHeader, or null when the read right is not withheld.
    public string? ReadWithheldReason
    {
        get
        {
            return IsReadWithheldByDelivery ? (DeliveryKinds.Contains(SecretDeliveryKind.Certificate) ? WithheldByMtls : WithheldByFederation)
                : IsReadWithheldByActor ? WithheldByActor
                : IsReadWithheldByStepUp ? WithheldByStepUp
                : null;
        }
    }

    public bool CanReadSecrets => Caller.CanReadSecrets;

    public bool CanWriteSecrets => Caller.CanWriteSecrets;

    // Makes the caller the ambient one of the request, for the paths without a caller parameter (binding reads).
    // Called by the handler itself: an AsyncLocal set inside an awaited method would not reach the handler's later calls.
    public SecretRights AsAmbient()
    {
        KeyValueCallerContext.Current = Caller;
        return this;
    }
}

public static class HttpRequestDataExtensions
{
    // Debug builds (DEV_AUTH) skip only the checks of users: User.Impersonation and the role. Machines are checked in
    // every build. Tests of those checks look at this.
#if DEV_AUTH
    public const bool IsDevelopmentAuthentication = true;
#else
    public const bool IsDevelopmentAuthentication = false;
#endif

    private const string NameClaimType = "name";

    // The same claims as the user name check of an account (AccountUserNameCheck).
    private static readonly string[] UniqueNameClaimTypes = [.. AccountUserNameCheck.UserNameClaimTypes];

    public static IReadOnlyList<Claim> GetClaims(this HttpRequestData @this)
    {
        @this.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.CachedClaims, out var claimMap);

        if (claimMap is IReadOnlyList<Claim> cachedClaims)
        {
            return cachedClaims;
        }

        var identity = @this.Identities.FirstOrDefault(i => i.IsAuthenticated);

        if (identity is null)
        {
            return [];
        }

        var claims = identity.Claims.ToList();
        @this.FunctionContext.Items[FunctionContextItemKeys.CachedClaims] = claims;
        return claims;
    }

    // The scopes the credentials carry: scp, roles and the scope claims, without an App. prefix. For a machine they are
    // the carried half of every scope check; for a user only User.Impersonation counts. Not skipped in Debug builds.
    public static IReadOnlySet<string> GetScopes(this HttpRequestData @this)
    {
        return @this.GetClaims()
            .Where(c => c.Type is "scp" or "roles" or ClaimTypes.Role || c.Type.EndsWith("/scope"))
            .SelectMany(c => c.Value.Split(' '))
            .Select(scope => scope.StartsWith("App.", StringComparison.OrdinalIgnoreCase) ? scope[4..] : scope)
            .ToHashSet();
    }

    // Who makes the request, for every audit stamp: the machine, or the account (its sub) with a display name from
    // the token, and Via the actor that acts for it (a Storyteller user token, whose name the bearer middleware read from
    // the account) with ViaClient the client app the person used with the actor. The profile resolver is not called, so
    // recording the actor adds no latency. Debug builds (DEV_AUTH) also serve requests without an identity; those are
    // System.
    public static AuditActor GetAuditActor(this HttpRequestData @this)
    {
        if (@this.TryGetApplicationIdentity(out var appId))
        {
            return AuditActor.Machine(appId);
        }

#if DEV_AUTH
        if (string.IsNullOrWhiteSpace(@this.GetClaim("sub", ClaimTypes.NameIdentifier)))
        {
            return AuditActor.System;
        }
#endif

        var name = @this.GetClaim(NameClaimType)?.Trim();
        var userName = @this.GetClaim(UniqueNameClaimTypes)?.Trim();
        var account = AuditActor.Account(
            @this.GetIdentityUniqueId(),
            string.IsNullOrEmpty(name) ? (string.IsNullOrEmpty(userName) ? null : userName) : name);
        if (!@this.TryGetDelegatedActor(out var actorId))
        {
            return account;
        }

        return account with { Via = actorId, ViaClient = @this.TryGetDelegatedClient(out var clientId) ? clientId : null };
    }

    // Who changes access in this request, for the access audit: the audit actor (with Via and ViaClient) and the invocation
    // id, the correlation id of the key/value audit too.
    public static AccessCaller GetAccessCaller(this HttpRequestData @this)
    {
        return new AccessCaller(@this.GetAuditActor()) { CorrelationId = @this.FunctionContext.InvocationId };
    }

    // Who the caller is for key/value secrets, and what it may do with secret values. A machine reads them with
    // Secrets.Read and writes them with Secrets.Write, each stored on the machine and carried by its credentials, in
    // every build; when the project limits its secrets to other machines (SecretDelivery: by the validated certificate or
    // the token of a federated machine this request came with, never by the stored credential kind), both are withheld, and
    // each is reported withheld only when the machine has it. A user needs ContributorWithSecrets for both, and no scope
    // gives them; Debug builds (DEV_AUTH) skip that role check. An actor under NoSecretReveal withholds the read right
    // of the user it acts for, in every build, and it is reported withheld only when the role gives it; the write right
    // stays, but for a request that passed by a write consent (WriteConsentScope), which never writes a secret. A
    // sign-in that is not recent (Auth:StepUp) withholds both rights, in every build, reported the same way; the actor
    // wins. Handlers call AsAmbient() on the result before they resolve bindings.
    public static async Task<SecretRights> GetSecretRightsAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        IKeyValuePolicyStore policies,
        string organization,
        string project)
    {
        RouteNames.EnsureOrganizationAndProject(organization, project);
        var actor = @this.GetAuditActor();
        var correlationId = @this.FunctionContext.InvocationId;

        if (@this.TryGetApplicationIdentity(out var appId))
        {
            // Only in the project of its credentials, before the policy or the machine is read. The machine of the access
            // check of this request, or one point read when there was none.
            MachineCredentialScope.EnsureIssuedFor(@this.FunctionContext, appId, organization, project);
            var machine = GetStoredMachine(@this) ?? await accessService.GetMachineAccessAsync(organization, project, appId);
            var granted = machine is null ? new HashSet<MachineScope>() : GetGrantedScopes(@this, machine);
            var canRead = granted.Contains(MachineScope.SecretsRead);
            var canWrite = granted.Contains(MachineScope.SecretsWrite);
            var hasCertificate = @this.FunctionContext.Items.ContainsKey(FunctionContextItemKeys.PresentingCertificateThumbprint);
            var channel = hasCertificate ? KeyValueChannel.MachineMtls : KeyValueChannel.MachineToken;
            var policy = await policies.GetAsync(organization, project);
            var withheld = !SecretDelivery.Accepts(policy.SecretDeliveryKinds, hasCertificate, FederatedMachineAccess.IsFederated(@this.FunctionContext));
            var machineCaller = new KeyValueCaller(actor, canRead && !withheld, canWrite && !withheld, channel) { CorrelationId = correlationId };
            return new SecretRights(machineCaller, IsReadWithheldByDelivery: canRead && withheld, IsWriteWithheldByDelivery: canWrite && withheld)
            {
                DeliveryKinds = policy.SecretDeliveryKinds,
            };
        }

#if DEV_AUTH
        var canReadSecrets = true;
        var canWriteSecrets = true;
#else
        var canReadSecrets = false;
        var canWriteSecrets = false;

        // A token that does not act for a user has no account to look up; the access check refused it already.
        if (@this.GetScopes().Contains(Scopes.User.Impersonation))
        {
            var accountId = @this.GetIdentityUniqueId();
            var accessRole = await accessService.GetAccountRoleAsync(accountId, $"{organization}.{project}");
            canReadSecrets = canWriteSecrets = accessRole >= AccountRole.ContributorWithSecrets;
        }
#endif

        // After the DEV_AUTH block, so the restriction of the actor and the step-up hold in every build.
        var withheldByActor = canReadSecrets && @this.HasActorRestriction(ActorRestrictions.NoSecretReveal);
        var writeWithheldByActor = canWriteSecrets && WriteConsentScope.IsActive;
        var recency = @this.GetSignInRecency();
        var readWithheldByStepUp = canReadSecrets && !withheldByActor && !recency.IsRecent;
        var writeWithheldByStepUp = canWriteSecrets && !writeWithheldByActor && !recency.IsRecent;
        var user = new KeyValueCaller(
            actor,
            canReadSecrets && !withheldByActor && !readWithheldByStepUp,
            canWriteSecrets && !writeWithheldByActor && !writeWithheldByStepUp,
            KeyValueChannel.User) { CorrelationId = correlationId };
        return new SecretRights(user, IsReadWithheldByDelivery: false, IsWriteWithheldByDelivery: false)
        {
            IsReadWithheldByActor = withheldByActor,
            IsWriteWithheldByActor = writeWithheldByActor,
            IsReadWithheldByStepUp = readWithheldByStepUp,
            IsWriteWithheldByStepUp = writeWithheldByStepUp,
            StepUpMaxAge = recency.MaxAge,
        };
    }

    // How recent the sign-in of the user is (Auth:StepUp), as the bearer middleware judged it. Machines never need a
    // step-up. A user request without the judgement never passed the bearer middleware: it is not recent where the host's
    // settings turn the step-up on for its provider (in Debug builds only an explicit Enabled true does) and needs none
    // where they turn it off; where the host registers no settings, it needs none in Debug builds (DEV_AUTH, which serve
    // requests without an identity) and is not recent otherwise.
    public static SignInRecency GetSignInRecency(this HttpRequestData @this)
    {
        if (@this.IsApplicationIdentity())
        {
            return SignInRecency.NotRequired(StepUpOptions.DefaultMaxAge);
        }

        if (@this.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.SignInRecency, out var value) && value is SignInRecency recency)
        {
            return recency;
        }

        var services = @this.FunctionContext.InstanceServices;
        var options = services?.GetService<IOptions<StepUpOptions>>()?.Value;
        var provider = services?.GetService<IOptions<UserAuthenticationOptions>>()?.Value.Provider;

        if (options is not null && provider is { } kind)
        {
            // Turned on for the provider, in a Debug build only by Enabled true: a request without the judgement has no
            // sign-in to count.
            return options.IsEnabledFor(kind, IsDevelopmentAuthentication)
                ? SignInRecency.Stale(options.MaxAge)
                : SignInRecency.NotRequired(options.MaxAge);
        }

        var maxAge = options?.MaxAge ?? StepUpOptions.DefaultMaxAge;
        return IsDevelopmentAuthentication
            ? SignInRecency.NotRequired(maxAge)
            : SignInRecency.Stale(maxAge);
    }

    public static bool HasRecentSignIn(this HttpRequestData @this)
    {
        return @this.GetSignInRecency().IsRecent;
    }

    // The guard of an operation that changes roles or members or gives out a machine credential: 401 StepUpRequired with
    // the RFC 9470 challenge when the sign-in of the user is not recent. Called after the refusals a new sign-in cannot
    // fix, and outside any try that maps exceptions to results, so the challenge header is kept. Machines pass.
    public static void EnsureRecentSignIn(this HttpRequestData @this)
    {
        var recency = @this.GetSignInRecency();

        if (!recency.IsRecent)
        {
            throw new StepUpRequiredException(recency.MaxAge);
        }
    }

    // The scopes a machine may use in this request: stored on the machine and carried by its credentials. It reads the
    // machine of the access check (the view transfer checks its kinds with it), so it is called after one, for machines.
    public static IReadOnlySet<MachineScope> GetGrantedMachineScopes(this HttpRequestData @this)
    {
        var machine = GetStoredMachine(@this)
            ?? throw new InvalidOperationException("The scopes of a machine are known only after the access check of the machine.");
        return GetGrantedScopes(@this, machine);
    }

    // Response headers through the ASP.NET Core integration; a test context without it is left alone.
    public static void SetResponseHeader(this HttpRequestData @this, string name, string value)
    {
        var httpContext = @this.FunctionContext.GetHttpContext();

        if (httpContext is not null)
        {
            httpContext.Response.Headers[name] = value;
        }
    }

    // Responses that carry a secret value are never cached.
    public static void MarkNoStore(this HttpRequestData @this)
    {
        @this.SetResponseHeader("Cache-Control", "no-store");
    }

    // An authenticated user without the role gets 403, never 401, so clients do not sign in again for nothing.
    public static void EnsureRole(AccountRole actualRole, AccountRole minimalRole, string accessPointKey)
    {
        if (actualRole < minimalRole)
        {
            throw new AccessDeniedException($"No {minimalRole:G} access to '{accessPointKey}'.");
        }
    }

    // The guard of a route for users only: a machine is refused in every build (403, whatever its credentials carry),
    // with the route's own message when it has one. Of a function marked [UserOnly] MachineAllowListMiddleware refuses it
    // before, so this is the second line; of a mode of a function that machines may call it is the only one. Then the
    // token must act for a user (User.Impersonation, 401), which Debug builds (DEV_AUTH) skip.
    public static void EnsureUser(this HttpRequestData @this, string machineMessage = UserOnlyAttribute.DefaultMachineMessage)
    {
        if (@this.IsApplicationIdentity())
        {
            throw new AccessDeniedException(machineMessage);
        }

#if !DEV_AUTH
        EnsureActsForUser(@this);
#endif
    }

    // A route for users only, on an access point (an organization, or organization.project): EnsureUser, then the role
    // (403), which Debug builds (DEV_AUTH) skip, then the deleted-target gate (404 OrganizationDeleted or ProjectDeleted).
    // A key splits at its first dot, as the deletion service splits it (a legacy dotted project keeps its dots).
    public static async Task CheckUserAccessToAsync(this HttpRequestData @this, IAccessService accessService, string accessPointKey, AccountRole minimalRole)
    {
        var segments = accessPointKey.Split('.', 2);
        await CheckUserAccessAsync(@this, accessService, accessPointKey, segments[0], segments.Length == 2 ? segments[1] : null, minimalRole);
    }

    // The organization alone: its role, then its own stamp.
    public static async Task CheckUserAccessToOrganizationAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        string organization,
        AccountRole minimalRole)
    {
        RouteNames.EnsureOrganization(organization);
        await CheckUserAccessAsync(@this, accessService, organization, organization, project: null, minimalRole);
    }

    public static async Task CheckUserAccessToProjectAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        string organization,
        string project,
        AccountRole minimalRole)
    {
        RouteNames.EnsureOrganizationAndProject(organization, project);
        await CheckUserAccessAsync(@this, accessService, $"{organization}.{project}", organization, project, minimalRole);
    }

    // The gate of a view, for every view a handler names (the {view} of its route, the {viewTo} of a diff, the view of a
    // query or a body), right after the access check of its project: a deleted view answers 404 ViewDeleted with the
    // deletion in Details, to machines too but without who deleted it (a deleted view does not refuse the project's
    // machines, spec 424-390 D14). It uses the state the access check read; without one (no check ran for this project) it
    // reads it, and then a deleted organization or project answers as the access check would (404 for users, 401 for
    // machines). The lifecycle routes of a view never call it: a deleted view is what they are about.
    public static async Task EnsureViewActiveAsync(this HttpRequestData @this, string organization, string project, string view)
    {
        var isMachine = @this.IsApplicationIdentity();
        var state = TryGetCheckedDeletionState(@this, organization, project)
            ?? await ReadDeletionStateAsync(@this, organization, project, isMachine);

        if (state.Find(view.Trim()) is not { } notice)
        {
            return;
        }

        if (notice.Kind != DeletionTargetKind.View)
        {
            EnsureNotDeleted(notice, isMachine);
        }

        var refusal = new TargetDeletedException(notice);
        throw isMachine ? refusal.WithoutActor() : refusal;
    }

    // The reader of the deletion stamps, from the services of the invocation. It is required: a host without it fails
    // every request that asks (500) instead of serving deleted targets (spec 424-390 D16).
    public static IDeletionStateReader GetDeletionStateReader(this HttpRequestData @this)
    {
        return @this.FunctionContext.InstanceServices.GetRequiredService<IDeletionStateReader>();
    }

    // The guard of the operations no actor may call for the person (ActorRefusedOperations: deleting, restoring and
    // purging an organization, a project or a view, and the write consents): a person's token through any actor is refused
    // with 403 ActorRestricted, whatever the actor's restrictions, in every build. Direct users and machines pass; a machine is
    // refused by EnsureUser before this. The message says what needs the person's own sign-in.
    public static void EnsureNoActor(this HttpRequestData @this, string message = ActorRefusedOperations.Message)
    {
        if (@this.TryGetDelegatedActor(out _))
        {
            throw new AccessDeniedException(message, ErrorCodes.ActorRestricted);
        }
    }

    // The lifecycle of an organization or a project (its preview, delete, restore and purge): EnsureUser, then the Owner
    // role of the organization for an organization key, and of the project or of its organization for a project key
    // (403), which Debug builds (DEV_AUTH) skip. The account is read once, and its map is the authority as for every other
    // check of a user. It never asks whether the target is deleted: the Owner of a deleted organization restores it here.
    // A key splits at its first dot, as the deletion service splits it (a legacy dotted project keeps its dots).
    public static async Task CheckUserMayManageDeletionAsync(this HttpRequestData @this, IAccessService accessService, string accessPointKey)
    {
        @this.EnsureUser();

        if (UserRoleChecks.AreSkipped)
        {
            return;
        }

        var segments = accessPointKey.Split('.', 2);
        var organization = segments[0];
        var isProject = segments.Length == 2;

        if (segments.Any(string.IsNullOrWhiteSpace))
        {
            throw new AccessDeniedException($"No Owner access to '{accessPointKey}'.");
        }

        var account = await accessService.GetAccountAsync(@this.GetIdentityUniqueId());
        var map = account?.AccessMap;

        if (RoleIn(map, organization) == AccountRole.Owner || (isProject && RoleIn(map, accessPointKey) == AccountRole.Owner))
        {
            return;
        }

        throw new AccessDeniedException(isProject
            ? $"No Owner access to '{accessPointKey}' or to its organization '{organization}'."
            : $"No Owner access to '{accessPointKey}'.");

        static AccountRole RoleIn(IReadOnlyDictionary<string, AccountRole>? map, string key)
        {
            return map is not null && map.TryGetValue(key, out var role) ? role : AccountRole.None;
        }
    }

    // An operation of the whole project (lists, key/values, templates, type-level schemas, transfers). A machine
    // restricted to an annotation is refused. A machine needs every scope, in the order given: the runtime scope
    // first, then the management scope of a management operation. Users need the role, never a scope.
    public static Task CheckAccessToProjectAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        string organization,
        string project,
        AccountRole minimalRole,
        MachineScope scope,
        params MachineScope[] moreScopes)
    {
        return CheckAccessAsync(@this, accessService, organization, project, minimalRole, static restriction => restriction.EnsureUnrestricted(), [scope, .. moreScopes], needsAnyScope: false);
    }

    // Project metadata without annotation data (the views, the binding catalog): every machine of the project reads it,
    // also one restricted to an annotation. A machine needs one of the scopes, any one.
    public static Task CheckAccessToProjectMetadataAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        string organization,
        string project,
        AccountRole minimalRole,
        MachineScope scope,
        params MachineScope[] orScopes)
    {
        return CheckAccessAsync(@this, accessService, organization, project, minimalRole, static _ => { }, [scope, .. orScopes], needsAnyScope: true);
    }

    // An operation on one annotation and what lies below it. A machine restricted to an annotation passes for that
    // annotation and its descendants. The key is the raw text of the request, parsed the way the handler parses it
    // afterwards; a key that does not parse is outside of every restriction. A machine needs every scope, in order.
    public static Task CheckAccessToAnnotationAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        string organization,
        string project,
        string annotationKey,
        AccountRole minimalRole,
        MachineScope scope,
        params MachineScope[] moreScopes)
    {
        return CheckAccessAsync(@this, accessService, organization, project, minimalRole, restriction => restriction.EnsureAllows([annotationKey]), [scope, .. moreScopes], needsAnyScope: false);
    }

    // An operation on several annotations (the keys of a bulk body): a restricted machine needs every key in its scope.
    // Returns the restriction (None for users) for handlers that also filter what the operation answers. A machine
    // needs every scope, in order.
    public static Task<MachineAnnotationRestriction> CheckAccessToAnnotationsAsync(
        this HttpRequestData @this,
        IAccessService accessService,
        string organization,
        string project,
        IEnumerable<string?> annotationKeys,
        AccountRole minimalRole,
        MachineScope scope,
        params MachineScope[] moreScopes)
    {
        return CheckAccessAsync(@this, accessService, organization, project, minimalRole, restriction => restriction.EnsureAllows(annotationKeys), [scope, .. moreScopes], needsAnyScope: false);
    }

    public static string GetIdentityUniqueName(this HttpRequestData @this)
    {
        return GetRequiredClaim(@this, UniqueNameClaimTypes).Trim();
    }

    public static string GetIdentityName(this HttpRequestData @this)
    {
        return GetRequiredClaim(@this, NameClaimType).Trim();
    }

    // Token claims win. The provider's resolver (AuthKit only) fills what the token lacks,
    // so a deployment without a JWT template can still register accounts.
    public static async Task<(string UserName, string Name)> GetIdentityProfileAsync(
        this HttpRequestData @this,
        IUserProfileResolver? profileResolver)
    {
        var userName = @this.GetClaim(UniqueNameClaimTypes)?.Trim();
        var name = @this.GetClaim(NameClaimType)?.Trim();

        if (profileResolver is not null && (string.IsNullOrEmpty(userName) || string.IsNullOrEmpty(name)))
        {
            var profile = await profileResolver.ResolveAsync(@this.GetIdentityUniqueId(), @this.FunctionContext.CancellationToken);
            userName = string.IsNullOrEmpty(userName) ? profile?.UserName?.Trim() ?? userName : userName;
            name = string.IsNullOrEmpty(name) ? profile?.Name?.Trim() ?? name : name;
        }

        return (
            userName ?? throw new SecurityTokenException($"Missing {UniqueNameClaimTypes[0]} claim."),
            name ?? throw new SecurityTokenException($"Missing {NameClaimType} claim."));
    }

    public static string GetIdentityUniqueId(this HttpRequestData @this)
    {
        return GetRequiredClaim(@this, "sub", ClaimTypes.NameIdentifier).Trim();
    }

    // The id an account is created under. Under Entra ID the provider module writes sub as {tid}:{oid} (UserIdentity);
    // any other id there is a programming error (500), and no account is created with it.
    public static string GetRegistrationAccountId(this HttpRequestData @this, IdentityProviderKind provider)
    {
        var accountId = @this.GetIdentityUniqueId();

        if (provider == IdentityProviderKind.EntraId && !UserIdentity.IsEntraAccountId(accountId))
        {
            throw new InvalidOperationException("An Entra ID account is created under {tid}:{oid} only, and the identity of the request has another form.");
        }

        return accountId;
    }

    public static bool IsApplicationIdentity(this HttpRequestData @this)
    {
        return TryGetApplicationIdentity(@this, out _);
    }

    public static bool TryGetApplicationIdentity(this HttpRequestData @this, [MaybeNullWhen(false)] out string appId)
    {
        if (@this.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.MachineIdentity, out var value)
            && value is string machineId
            && !string.IsNullOrEmpty(machineId))
        {
            appId = machineId;
            return true;
        }

        appId = null;
        return false;
    }

    // The actor that acts for the user (the act.sub of a Storyteller user token, such as the MCP server). The request is
    // still the user's: roles decide, and the actor's restrictions narrow what the user may do.
    public static bool TryGetDelegatedActor(this HttpRequestData @this, [MaybeNullWhen(false)] out string actorId)
    {
        if (@this.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.DelegatedActor, out var value)
            && value is string delegatedActor
            && !string.IsNullOrEmpty(delegatedActor))
        {
            actorId = delegatedActor;
            return true;
        }

        actorId = null;
        return false;
    }

    // The client app the person used with the actor (the subject_client_id of a Storyteller user token); false for a direct
    // call, and for a token whose subject token named no client.
    public static bool TryGetDelegatedClient(this HttpRequestData @this, [MaybeNullWhen(false)] out string clientId)
    {
        if (@this.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.DelegatedClient, out var value)
            && value is string delegatedClient
            && !string.IsNullOrEmpty(delegatedClient))
        {
            clientId = delegatedClient;
            return true;
        }

        clientId = null;
        return false;
    }

    // True when the actor of the request carries the restriction (ActorRestrictions); false for every direct call.
    public static bool HasActorRestriction(this HttpRequestData @this, string restriction)
    {
        return @this.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.DelegatedRestrictions, out var value)
            && value is IReadOnlyCollection<string> restrictions
            && restrictions.Contains(restriction, StringComparer.Ordinal);
    }

    public static string? GetClaim(this HttpRequestData @this, params string[] claimTypes)
    {
        var claims = @this.GetClaims();

        foreach (var claimType in claimTypes)
        {
            var claim = claims.FirstOrDefault(c => c.Type == claimType);
            if (claim is not null)
            {
                return claim.Value;
            }
        }

        return null;
    }

    public static string GetRequiredClaim(this HttpRequestData @this, params string[] claimTypes)
    {
        var claims = @this.GetClaims();

        foreach (var claimType in claimTypes)
        {
            var claim = claims.FirstOrDefault(c => c.Type == claimType);
            if (claim is not null)
            {
                return claim.Value;
            }
        }

        throw new SecurityTokenException($"Missing {claimTypes[0]} claim.");
    }

    // The organization and project are the handler's own, as they are: never joined and split again (424-241). Both are
    // names (400 InvalidName). Machines: the project of the credentials is the route's (401, before anything of it is read), the
    // machine document of the project (401 without it; a federated machine also gets its kind checked), the credential
    // policy (401), the deleted-target gate (401: the machines of a deleted organization or project are refused as if they
    // were gone, whatever their scopes and their plan), the plan of the organization for a bearer machine (403
    // FeatureNotInPlan; the others are checked by MachineAuthenticationMiddleware), what the operation reaches against the annotation restriction of the machine (403
    // AnnotationRestricted), and then the scopes of the operation (403 AccessDenied). Machines have no role and are
    // checked in every build, Debug (DEV_AUTH) too. Users: the checks of CheckUserAccessAsync on the project's access point.
    private static async Task<MachineAnnotationRestriction> CheckAccessAsync(
        HttpRequestData request,
        IAccessService accessService,
        string organization,
        string project,
        AccountRole minimalRole,
        Action<MachineAnnotationRestriction> ensureReach,
        IReadOnlyList<MachineScope> scopes,
        bool needsAnyScope)
    {
        RouteNames.EnsureOrganizationAndProject(organization, project);

        if (request.TryGetApplicationIdentity(out var appId))
        {
            MachineCredentialScope.EnsureIssuedFor(request.FunctionContext, appId, organization, project);

            // A federated machine: one point read checks the kind of its token too.
            var machine = FederatedMachineAccess.IsFederated(request.FunctionContext)
                ? await FederatedMachineAccess.EnsureAllowedAsync(request, accessService, organization, project, appId)
                : await accessService.GetMachineAccessAsync(organization, project, appId)
                    ?? throw new SecurityTokenException($"The machine {appId} doesn't exist in the project {organization}.{project}.");

            // Kept for the secret rights and the view transfer of this request, so they need no second read.
            request.FunctionContext.Items[FunctionContextItemKeys.StoredMachine] = machine;

            await MachineCredentialPolicy.EnsureAllowedAsync(request.FunctionContext, organization, project);

            // A machine may take a copy of up to a minute, as it takes its policies.
            await EnsureTargetActiveAsync(request, organization, project, isMachine: true);
            await MachineCredentialPolicy.EnsureInPlanAsync(request.FunctionContext, organization);

            var restriction = MachineAnnotationRestriction.From(machine.AnnotationKey);
            ensureReach(restriction);

            if (needsAnyScope)
            {
                EnsureAnyMachineScope(request, machine, scopes);
            }
            else
            {
                EnsureMachineScopes(request, machine, scopes);
            }

            return restriction;
        }

        await CheckUserAccessAsync(request, accessService, $"{organization}.{project}", organization, project, minimalRole);
        return MachineAnnotationRestriction.None;
    }

    // Users: EnsureUser, then the role on the access point (403), then the deleted-target gate: a deleted organization, or
    // a project of a deleted organization, answers 404 OrganizationDeleted, a deleted project 404 ProjectDeleted, with the
    // deletion in Details. After the role, so a caller without access never learns that a target was deleted (spec
    // 424-390 D5). Debug builds (DEV_AUTH) skip User.Impersonation and the role, never the gate, so they also serve
    // requests without an identity; a test may turn the role check on (UserRoleChecks). Users always read the stamps
    // fresh: a deletion is gone for people at once.
    private static async Task CheckUserAccessAsync(
        HttpRequestData request,
        IAccessService accessService,
        string accessPointKey,
        string organization,
        string? project,
        AccountRole minimalRole)
    {
        request.EnsureUser();

        if (!UserRoleChecks.AreSkipped)
        {
            await EnsureUserRoleAsync(request, accessService, accessPointKey, minimalRole);
        }

        await EnsureTargetActiveAsync(request, organization, project, isMachine: false);
    }

    // The deleted-target gate of an access check: reads the stamps of the organization and the project (users fresh,
    // machines from a copy of up to a minute), keeps them for the views of the request, and refuses a deleted target. A
    // blank organization names no target: the role check refused it already, or a Debug build has nothing to read.
    private static async Task EnsureTargetActiveAsync(HttpRequestData request, string organization, string? project, bool isMachine)
    {
        if (string.IsNullOrWhiteSpace(organization))
        {
            return;
        }

        var state = await ReadDeletionStateAsync(request, organization, project, isMachine);

        if (state.Find() is { } notice)
        {
            EnsureNotDeleted(notice, isMachine);
        }
    }

    // A deleted organization or project: TargetDeletedException (404) for users; for machines a SecurityTokenException
    // (a bare 401), as for a machine that is gone, since their target's deletion revokes them.
    [DoesNotReturn]
    private static void EnsureNotDeleted(DeletionNotice notice, bool isMachine)
    {
        if (isMachine)
        {
            throw new SecurityTokenException(notice.Kind == DeletionTargetKind.Organization
                ? $"The organization '{notice.Organization}' of the machine was deleted."
                : $"The project '{notice.Organization}.{notice.Project}' of the machine was deleted.");
        }

        throw new TargetDeletedException(notice);
    }

    private static async Task<DeletionState> ReadDeletionStateAsync(HttpRequestData request, string organization, string? project, bool isMachine)
    {
        var projectOrNone = string.IsNullOrWhiteSpace(project) ? null : project;
        var state = await request.GetDeletionStateReader().GetStateAsync(organization, projectOrNone, allowCached: isMachine, request.FunctionContext.CancellationToken);
        request.FunctionContext.Items[FunctionContextItemKeys.DeletionState] = new CheckedDeletionState(organization, projectOrNone, state);
        return state;
    }

    // The state the access check of this request read for exactly this organization and project, or null.
    private static DeletionState? TryGetCheckedDeletionState(HttpRequestData request, string organization, string project)
    {
        return request.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.DeletionState, out var value)
            && value is CheckedDeletionState checkedState
            && string.Equals(checkedState.Organization, organization, StringComparison.Ordinal)
            && string.Equals(checkedState.Project, project, StringComparison.Ordinal)
                ? checkedState.State
                : null;
    }

    private static async Task EnsureUserRoleAsync(HttpRequestData request, IAccessService accessService, string accessPointKey, AccountRole minimalRole)
    {
        var accountId = request.GetIdentityUniqueId();
        var accessRole = await accessService.GetAccountRoleAsync(accountId, accessPointKey);
        EnsureRole(accessRole, minimalRole, accessPointKey);
    }

    // A user token carries User.Impersonation; data scopes in it are ignored, the role decides.
    private static void EnsureActsForUser(HttpRequestData request)
    {
        if (!request.GetScopes().Contains(Scopes.User.Impersonation))
        {
            throw new SecurityTokenException($"The token does not act for a user: the scope {Scopes.User.Impersonation} is missing.");
        }
    }

    // The machine document is the source of truth and the credentials can only narrow it: each scope must be stored on
    // the machine, so an app role or a provider permission added outside Storyteller grants nothing, and carried by the
    // request, so a federated token that asked for a subset stays within it.
    private static void EnsureMachineScopes(HttpRequestData request, IMachineAccess machine, IReadOnlyList<MachineScope> scopes)
    {
        var carried = request.GetScopes();

        foreach (var scope in scopes)
        {
            var name = ToScopeString(scope);

            if (!machine.Scopes.Contains(scope))
            {
                throw new AccessDeniedException($"This operation needs the scope {name}, which the machine was not created with.");
            }

            if (!carried.Contains(name))
            {
                throw new AccessDeniedException($"This operation needs the scope {name}, which the credentials of the machine do not carry.");
            }
        }
    }

    // One of the scopes is enough. Without any of them stored the machine was not created for the operation; with
    // some stored but none of those carried, its credentials narrowed it out.
    private static void EnsureAnyMachineScope(HttpRequestData request, IMachineAccess machine, IReadOnlyList<MachineScope> scopes)
    {
        var carried = request.GetScopes();
        var stored = scopes.Where(scope => machine.Scopes.Contains(scope)).ToList();

        if (stored.Any(scope => carried.Contains(ToScopeString(scope))))
        {
            return;
        }

        var names = scopes.Select(ToScopeString).Distinct().ToList();
        var needs = names.Count < 2
            ? $"the scope {names[0]}"
            : $"one of the scopes {string.Join(", ", names.Take(names.Count - 1))} or {names[^1]}";

        throw new AccessDeniedException(stored.Count == 0
            ? $"This operation needs {needs}, which the machine was not created with."
            : $"This operation needs {needs}, which the credentials of the machine do not carry.");
    }

    private static string ToScopeString(MachineScope scope)
    {
        return MachineScopes.ToScopeString(scope)
            ?? throw new ArgumentOutOfRangeException(nameof(scope), scope, "Not a machine scope.");
    }

    private static IMachineAccess? GetStoredMachine(HttpRequestData request)
    {
        return request.FunctionContext.Items.TryGetValue(FunctionContextItemKeys.StoredMachine, out var value)
            ? value as IMachineAccess
            : null;
    }

    private static HashSet<MachineScope> GetGrantedScopes(HttpRequestData request, IMachineAccess machine)
    {
        var carried = request.GetScopes();
        return machine.Scopes
            .Where(scope => MachineScopes.ToScopeString(scope) is { } name && carried.Contains(name))
            .ToHashSet();
    }

    // The deletion state of a request (FunctionContextItemKeys.DeletionState) and the target it was read for.
    private sealed record CheckedDeletionState(string Organization, string? Project, DeletionState State);
}
