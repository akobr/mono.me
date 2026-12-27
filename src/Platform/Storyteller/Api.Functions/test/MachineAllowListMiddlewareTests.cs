using System.Net;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Azure.Core.Serialization;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The allow-list of the functions a machine may call (424-58): without [MachineAllowed] a machine is refused with 403
// AccessDenied before the function runs; every other caller passes unchanged. MachineAllowListHttpTests runs it in the
// whole pipeline, with machines of every credential kind.
public class MachineAllowListMiddlewareTests
{
    [Theory]
    [InlineData(nameof(AccessHttp.PostMachines), UserOnlyRoutes.MachineMessage)]
    [InlineData(nameof(ProjectSettingsHttp.SetProjectSettings), ProjectSettingsHttp.ChangingSettingsNeedsUser)]
    [InlineData("AFunctionNobodyMarked", UserOnlyRoutes.MachineMessage)]
    public async Task Machine_IsRefusedAFunctionWithoutTheMark_BeforeItRuns_AndTheRefusalIsLogged(string functionName, string message)
    {
        var logger = new CapturingLogger<MachineAllowListMiddleware>();
        var called = false;

        var act = () => new MachineAllowListMiddleware(logger).Invoke(Machine(functionName), _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        await UserOnlyRoutes.ShouldRefuseMachineAsync(act, message);
        called.ShouldBeFalse();
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldBe($"A request {functionName} of the machine {TestRequests.MachineId} is refused: the function is not open to machines");
    }

    // Whatever the credentials carry: every machine scope and User.Impersonation do not open a function.
    [Fact]
    public async Task Machine_PassesExactlyToTheMarkedFunctions()
    {
        var passed = new List<string>();

        foreach (var name in ApiFunctions.All.Keys)
        {
            var context = (TestFunctionContext)UserOnlyRoutes.Machine().FunctionContext;
            context.Definition = new NamedFunctionDefinition(name);

            try
            {
                if (await PassesAsync(context))
                {
                    passed.Add(name);
                }
            }
            catch (AccessDeniedException)
            {
                // closed to machines
            }
        }

        passed.ShouldBe(ApiFunctions.All.Where(function => function.Value.IsDefined(typeof(MachineAllowedAttribute), inherit: false)).Select(function => function.Key), ignoreOrder: true);
        passed.ShouldContain(nameof(ConfigurationHttp.GetConfigurationResolved));
        passed.ShouldContain(nameof(CertificatesHttp.PostRenewCertificate));
        passed.ShouldNotContain(nameof(AccessHttp.GetMachines));
    }

    // They give everybody the same document, so a client that sends its credentials gets it too.
    [Theory]
    [InlineData("RenderSwaggerDocument")]
    [InlineData("RenderOpenApiDocument")]
    [InlineData("RenderSwaggerUI")]
    [InlineData("RenderOAuth2Redirect")]
    public async Task Machine_PassesToTheOpenApiDocument(string functionName)
    {
        (await PassesAsync(Machine(functionName))).ShouldBeTrue();
    }

    // Without a machine identity nothing is decided, not even the function's name is read (a context without a definition
    // throws): users, users through an actor, anonymous requests, timers and queues.
    [Fact]
    public async Task OtherCallers_PassUnchanged()
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        (await PassesAsync(TestRequests.User("POST").FunctionContext)).ShouldBeTrue();
        (await PassesAsync(TestRequests.DelegatedUser(method: "POST").FunctionContext)).ShouldBeTrue();
        (await PassesAsync(FunctionTestDoubles.CreateRequest(services).Context)).ShouldBeTrue();
        (await PassesAsync(FunctionTestDoubles.CreateNonHttp(services))).ShouldBeTrue();
    }

    // Inside ExceptionHandlingMiddleware, as the API registers it: the refusal is a 403 with an ErrorResponse.
    [Fact]
    public async Task Refusal_IsAnswered403WithTheErrorCode()
    {
        var services = new ServiceCollection()
            .AddSingleton(Options.Create(new WorkerOptions { Serializer = new JsonObjectSerializer() }))
            .BuildServiceProvider();
        var (context, _) = FunctionTestDoubles.CreateRequest(services, method: "DELETE");
        context.Definition = new NamedFunctionDefinition(nameof(KeyValuesHttp.PurgeKeyValues));
        context.Items[FunctionContextItemKeys.MachineIdentity] = TestRequests.MachineId;
        var bindings = ExceptionHandlingMiddlewareTests.BindingsFeature.Create();
        ((TestInvocationFeatures)context.Features).Set(ExceptionHandlingMiddlewareTests.BindingsFeature.FeatureType, bindings);
        var allowList = new MachineAllowListMiddleware(NullLogger<MachineAllowListMiddleware>.Instance);

        await new ExceptionHandlingMiddleware(NullLogger<ExceptionHandlingMiddleware>.Instance)
            .Invoke(context, inner => allowList.Invoke(inner, _ => throw new InvalidOperationException("the function must not run")));

        var response = ((ExceptionHandlingMiddlewareTests.BindingsFeature)bindings).InvocationResult.ShouldBeOfType<TestHttpResponseData>();
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Body.Position = 0;
        using var body = JsonDocument.Parse(response.Body);
        body.RootElement.GetProperty(nameof(Models.ErrorResponse.ErrorCode)).GetString().ShouldBe(ErrorCodes.AccessDenied);
        body.RootElement.GetProperty(nameof(Models.ErrorResponse.Message)).GetString().ShouldBe("Only a user with the Administrator role may call this operation; machines cannot.");
    }

    private static TestFunctionContext Machine(string functionName)
    {
        var context = (TestFunctionContext)TestRequests.Machine().FunctionContext;
        context.Definition = new NamedFunctionDefinition(functionName);
        return context;
    }

    private static async Task<bool> PassesAsync(FunctionContext context)
    {
        var called = false;

        await new MachineAllowListMiddleware(NullLogger<MachineAllowListMiddleware>.Instance).Invoke(context, _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        return called;
    }
}
