using _42.Platform.Storyteller.Api.Security;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.TenantIsolation;

// The allow-list of machines (424-58) in the whole pipeline: the real middlewares as the API registers them and the real
// handlers, called by the machines of acme of TenantWorld.Callers, with every machine scope.
// That a machine gets past the gate of the functions it may call is TenantIsolationHttpTests' control.
[Collection(nameof(BearerValidationMode))]
public class MachineAllowListHttpTests
{
    public static TheoryData<string, TenantCaller> UserOnlyFunctions =>
        Matrix(ApiFunctions.All.Where(function => function.Value.IsDefined(typeof(UserOnlyAttribute), inherit: false)).Select(function => function.Key));

    public static TheoryData<string, TenantCaller> AnonymousFunctions =>
        Matrix(TenantRoutes.All.Where(route => route.Gate == TenantGate.Anonymous).Select(route => route.Function).Append(nameof(V1.FederationHttp.PostMachineToken)));

    private static string[] TokenEndpoints => [nameof(V1.FederationHttp.PostMachineToken), nameof(V1.TokenExchangeHttp.PostUserToken)];

    // The middleware refuses first; behind it the handler would, with the same status, code and text and before any
    // service. So a function for users only stays closed when one of the two is lost, and a client cannot tell them apart.
    [Theory]
    [MemberData(nameof(UserOnlyFunctions))]
    public async Task UserOnlyFunction_RefusesAMachine_InTheMiddleware_AndAgainInItsHandler(string function, TenantCaller machine)
    {
        var first = await InvokeAsync(function, machine);
        var second = await InvokeAsync(function, machine, without: typeof(MachineAllowListMiddleware));

        first.HandlerRan.ShouldBeFalse();
        second.HandlerRan.ShouldBeTrue();

        foreach (var outcome in new[] { first, second })
        {
            outcome.Status.ShouldBe(403, outcome.ToString());
            outcome.Reached.ShouldBeEmpty();
            outcome.Detail.ShouldNotBeNull();
            outcome.Detail.ShouldContain($"\"ErrorCode\":\"{ErrorCodes.AccessDenied}\"");
            outcome.Detail.ShouldContain($"\"Message\":\"{FunctionCallers.MachineRefusalOf(function)}\"");
        }
    }

    // A client may send its credentials to an anonymous function: `sform account ca` does, as a machine. It gets the status
    // of a request without credentials; only a token endpoint, which takes no Authorization header, may answer 400 instead.
    // A 500 is only a service of the handler, which the tests do not have.
    [Theory]
    [MemberData(nameof(AnonymousFunctions))]
    public async Task AnonymousFunction_AnswersAMachine(string function, TenantCaller machine)
    {
        var outcome = await InvokeAsync(function, machine);
        var anonymous = await InvokeAsync(function, caller: null);

        outcome.HandlerRan.ShouldBeTrue(outcome.ToString());

        if (outcome.Status != 400 || !TokenEndpoints.Contains(function))
        {
            outcome.Status.ShouldBe(anonymous.Status, outcome.ToString());
        }

        (outcome.Status < 500 || outcome.Reached.Count > 0).ShouldBeTrue(outcome.ToString());
    }

    private static async Task<TenantOutcome> InvokeAsync(string function, TenantCaller? caller, Type? without = null)
    {
        var world = await TenantWorld.GetAsync();
        TenantOutcome? outcome = null;

        await TenantPipeline.WithValidatedTokensAsync(async () =>
            outcome = await TenantPipeline.InvokeAsync(world, TenantRoutes.Get(function), caller, TenantIsolationHttpTests.A, without: without));

        return outcome!;
    }

    private static TheoryData<string, TenantCaller> Matrix(IEnumerable<string> functions)
    {
        var data = new TheoryData<string, TenantCaller>();

        foreach (var function in functions)
        {
            foreach (var machine in TenantWorld.Callers.Where(TenantWorld.IsMachine))
            {
                data.Add(function, machine);
            }
        }

        return data;
    }
}
