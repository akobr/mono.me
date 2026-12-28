using System.Collections.Frozen;
using System.Globalization;

using _42.Platform.Storyteller.Accessing;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Security;

// The restrictions ReadOnly and ReadOnlyWithoutConsent of a person's token through an actor (ActorRestrictions): every
// HTTP request other than GET, HEAD and OPTIONS is refused with 403 ActorReadOnly, except the functions of
// ReadOnlyOperations. Registered after BearerAuthenticationMiddleware, which stores the delegation, and inside
// ExceptionHandlingMiddleware, which answers the refusal. It comes before the role checks and the step-up: a method rule
// refuses uniformly and reveals nothing about roles, no new sign-in or role lifts it, and it covers the writes that need
// no role, the role checks of the services and DEV_AUTH builds. Machines, direct users, anonymous endpoints and timers
// pass unchanged. Every HTTP trigger declares its methods and the host names the function, so neither can be spoofed. The
// functions no actor may call (ActorRefusedOperations) are refused with ActorRestricted, the code their handlers give
// every other actor.
//
// Under ReadOnlyWithoutConsent alone, two more things pass: asking for a write consent, and a write of
// WriteConsentOperations in the project of its route while the person's consent for the client app holds (424-335). The
// consent is read for each such request, never from a cache, so a revoked one stops the next write; an error of the
// storage fails the request. A consent lifts only this rule: the role, the deleted-target gate and the step-up decide as
// before, and the rest of the request runs in a WriteConsentScope, where the limits of a consent hold (WriteConsentLimits).
// The refusals say whether a consent would help: WriteConsentRequired, or WriteConsentNotEnough for what none covers.
public class ActorRestrictionMiddleware : IFunctionsWorkerMiddleware
{
    public const string ReadOnlyMessage = "The token acts for the person through a client app that may only read; the change is refused.";

    private static readonly FrozenSet<string> ReadMethods = FrozenSet.ToFrozenSet(["GET", "HEAD", "OPTIONS"], StringComparer.OrdinalIgnoreCase);

    // The stricter one first: it wins when both are there.
    private static readonly string[] ReadOnlyRestrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.ReadOnlyWithoutConsent];

    private readonly ILogger<ActorRestrictionMiddleware> _logger;

    public ActorRestrictionMiddleware(ILogger<ActorRestrictionMiddleware> logger)
    {
        _logger = logger;
    }

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        if (GetReadOnlyRestriction(context) is { } restriction
            && await context.GetHttpRequestDataAsync() is { } request
            && !MayPass(context.FunctionDefinition.Name, request.Method))
        {
            var functionName = context.FunctionDefinition.Name;

            if (await RefuseAsync(context, request, functionName, restriction) is { } refusal)
            {
                // A refused write leaves no audit record, so this line is its trace.
                _logger.LogWarning(
                    "A request {FunctionName} {Method} of the account {AccountId} via {ActorId} (client {ClientId}) is refused with {ErrorCode}: the client app may only read ({Restriction})",
                    functionName,
                    request.Method,
                    request.GetClaim("sub"),
                    request.TryGetDelegatedActor(out var actorId) ? actorId : null,
                    DelegationLogScope.ClientOf(context),
                    refusal.ErrorCode,
                    restriction);
                throw refusal;
            }

            using (WriteConsentScope.Enter())
            {
                await next(context);
                return;
            }
        }

        await next(context);
    }

    public static AccessDeniedException ReadOnlyRefused()
    {
        return new AccessDeniedException(ReadOnlyMessage, ErrorCodes.ActorReadOnly);
    }

    public static AccessDeniedException ConsentRequired(string organization, string project)
    {
        return new AccessDeniedException(
            $"The token acts for the person through a client app that may only read in the project '{organization}.{project}' until the person allows it to write there; the change is refused.",
            ErrorCodes.WriteConsentRequired);
    }

    // True for a method that reads, and for a function that only reads (ReadOnlyOperations).
    internal static bool MayPass(string functionName, string method)
    {
        return ReadMethods.Contains(method) || ReadOnlyOperations.All.Contains(functionName);
    }

    // The refusal of a request that changes something, or null when the person allowed it.
    private static async Task<AccessDeniedException?> RefuseAsync(FunctionContext context, HttpRequestData request, string functionName, string restriction)
    {
        if (ActorRefusedOperations.All.Contains(functionName))
        {
            return ActorRefusedOperations.Refused(functionName);
        }

        if (restriction != ActorRestrictions.ReadOnlyWithoutConsent)
        {
            return ReadOnlyRefused();
        }

        // A consent is for one client app; a token that names none may only read, whatever it asks.
        if (!request.TryGetDelegatedActor(out var actorId) || !request.TryGetDelegatedClient(out var clientId))
        {
            return ReadOnlyRefused();
        }

        if (functionName == WriteConsentOperations.Request)
        {
            return null;
        }

        if (!WriteConsentOperations.CanBeAllowed(functionName, request)
            || !TryGetProject(context, functionName, out var organization, out var project))
        {
            return WriteConsentLimits.NotEnough($"{functionName} is not one of the operations a client app may be allowed.");
        }

        var consents = context.InstanceServices.GetRequiredService<IWriteConsentService>();
        var party = new WriteConsentParty(request.GetIdentityUniqueId(), actorId, clientId, organization, project);

        return await consents.FindConsentAsync(party, context.CancellationToken) is null
            ? ConsentRequired(organization, project)
            : null;
    }

    // The project of the route, from where the worker binds the handler's parameters. The binding data holds the values of
    // the query too, so they count only when the route itself names both; RouteNameMiddleware checked them as names.
    private static bool TryGetProject(FunctionContext context, string functionName, out string organization, out string project)
    {
        organization = project = string.Empty;
        var parameters = RouteNames.Of(functionName);

        if (!parameters.Contains(RouteNames.Organization, StringComparer.Ordinal) || !parameters.Contains(RouteNames.Project, StringComparer.Ordinal))
        {
            return false;
        }

        organization = Read(context, RouteNames.Organization);
        project = Read(context, RouteNames.Project);
        RouteNames.EnsureOrganizationAndProject(organization, project);
        return true;

        static string Read(FunctionContext context, string parameter)
        {
            return context.BindingContext.BindingData.TryGetValue(parameter, out var value)
                ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
                : string.Empty;
        }
    }

    // ReadOnly wins over ReadOnlyWithoutConsent: a token from before the setting changed, or an operator who turned the
    // consents off. Only the delegation the bearer middleware stored (FunctionContextItemKeys.DelegatedRestrictions) names
    // them.
    private static string? GetReadOnlyRestriction(FunctionContext context)
    {
        if (!context.Items.TryGetValue(FunctionContextItemKeys.DelegatedRestrictions, out var value)
            || value is not IReadOnlyCollection<string> restrictions)
        {
            return null;
        }

        return ReadOnlyRestrictions.FirstOrDefault(restriction => restrictions.Contains(restriction, StringComparer.Ordinal));
    }
}
