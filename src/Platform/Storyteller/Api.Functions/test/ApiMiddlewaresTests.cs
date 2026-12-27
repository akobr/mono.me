using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Security;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The registration Program.cs calls. Each place matters: the error handling answers what the others throw, the names of a
// route are checked before any credential is read, and the allow-list of machines and the restriction of actors need the
// identity the two authentication middlewares store.
public class ApiMiddlewaresTests
{
    private static readonly Type[] InOrder =
    [
        typeof(ExceptionHandlingMiddleware),
        typeof(TransportSecurityMiddleware),
        typeof(RouteNameMiddleware),
        typeof(MachineAuthenticationMiddleware),
        typeof(BearerAuthenticationMiddleware),
        typeof(MachineAllowListMiddleware),
        typeof(ActorRestrictionMiddleware),
    ];

    [Fact]
    public void Registration_HasEveryMiddleware_InItsOrder()
    {
        var worker = new TestWorkerApplicationBuilder(new ServiceCollection());

        worker.UseApiMiddlewares(isErrorReportingEnabled: false);

        worker.Middlewares.ShouldBe(InOrder);
    }

    [Fact]
    public void Registration_WithErrorReporting_StartsWithTheScopeOfTheInvocation()
    {
        var worker = new TestWorkerApplicationBuilder(new ServiceCollection());

        worker.UseApiMiddlewares(isErrorReportingEnabled: true);

        worker.Middlewares.ShouldBe([typeof(SentryScopeMiddleware), .. InOrder]);
    }
}
