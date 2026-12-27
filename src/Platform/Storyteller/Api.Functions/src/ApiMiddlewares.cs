using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Security;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Hosting;

namespace _42.Platform.Storyteller.Api;

// The middlewares of the API, in their order. Here and not in Program.cs, so that a test runs the registration itself: a
// security middleware that is lost or moved fails it.
internal static class ApiMiddlewares
{
    public static IFunctionsWorkerApplicationBuilder UseApiMiddlewares(this IFunctionsWorkerApplicationBuilder worker, bool isErrorReportingEnabled)
    {
        // First, when errors go to Sentry: the invocation's scope (route template, function, its own breadcrumbs) must
        // wrap the error log of ExceptionHandlingMiddleware.
        if (isErrorReportingEnabled)
        {
            worker.UseMiddleware<SentryScopeMiddleware>();
        }

        worker.UseMiddleware<ExceptionHandlingMiddleware>();
        worker.UseMiddleware<TransportSecurityMiddleware>();

        // Before any credential or storage is read: the organization, project and view of a route are names (424-241).
        worker.UseMiddleware<RouteNameMiddleware>();
        worker.UseMiddleware<MachineAuthenticationMiddleware>();
        worker.UseMiddleware<BearerAuthenticationMiddleware>();

        // Right after the two middlewares that store who calls: a machine passes only to a function marked
        // [MachineAllowed]. Then the restriction ReadOnly of a user's token through an actor, which refuses the changes of
        // a client app that may only read. Both come before any check of a handler.
        worker.UseMiddleware<MachineAllowListMiddleware>();
        worker.UseMiddleware<ActorRestrictionMiddleware>();

        return worker;
    }
}
