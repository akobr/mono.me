using System.Net;
using System.Text.Json;

using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.Transfers;
using _42.Platform.Storyteller.Api.V1;

using Azure.Core.Serialization;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The names of a route (424-241): an organization or project that breaks the name rules, or a view with a dot, is refused
// with 400 InvalidName before the next middleware (the credentials) runs; everything else passes unchanged.
public class RouteNameMiddlewareTests
{
    private const string KeyValue = nameof(KeyValuesHttp.SetKeyValue);

    public static TheoryData<string, string, string> InvalidNames => new()
    {
        { "a dotted organization", "acme.app", "x" },
        { "a dotted organization with a valid project", "acme.app", "billing" },
        { "a dotted project", "acme", "app.x" },
        { "a project with a type code", "acme", "app.rst" },
        { "an upper-case organization", "ACME", "billing" },
        { "a mixed-case project", "acme", "Billing" },
        { "a one-character project", "acme", "x" },
        { "an empty organization", string.Empty, "billing" },
        { "an organization with a space", "acme corp", "billing" },
        { "a long project", "acme", new string('a', 64) },
    };

    [Fact]
    public async Task ValidNames_Pass()
    {
        var outcome = await InvokeAsync(KeyValue, Route("acme", "billing", "default"));

        outcome.NextRan.ShouldBeTrue();
        outcome.Response.ShouldBeNull();
    }

    // A legacy view that breaks the name rules (upper case) stays reachable; only what makes keys ambiguous is refused.
    [Theory]
    [InlineData("Prod")]
    [InlineData("eu_prod")]
    [InlineData("x")]
    [InlineData("usage")]
    public async Task LegacyView_Passes(string view)
    {
        var outcome = await InvokeAsync(KeyValue, Route("acme", "billing", view));

        outcome.NextRan.ShouldBeTrue(view);
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public async Task InvalidOrganizationOrProject_Is400InvalidName(string label, string organization, string project)
    {
        var outcome = await InvokeAsync(KeyValue, Route(organization, project, "default"));

        outcome.ShouldBeRefused(label);
    }

    [Theory]
    [InlineData("prod.eu")]
    [InlineData("default.rst")]
    [InlineData("")]
    [InlineData("pro d")]
    [InlineData("a/b")]
    public async Task InvalidView_Is400InvalidName(string view)
    {
        var outcome = await InvokeAsync(KeyValue, Route("acme", "billing", view));

        outcome.ShouldBeRefused(view);
    }

    [Fact]
    public async Task ViewLongerThanTheBound_Is400InvalidName()
    {
        (await InvokeAsync(KeyValue, Route("acme", "billing", new string('a', RouteNames.MaxViewLength)))).NextRan.ShouldBeTrue();
        (await InvokeAsync(KeyValue, Route("acme", "billing", new string('a', RouteNames.MaxViewLength + 1)))).ShouldBeRefused("too long");
    }

    // The second view of the view diff is a view too.
    [Fact]
    public async Task DottedViewTo_Is400InvalidName()
    {
        var values = Route("acme", "billing", "default");
        values[RouteNames.ViewTo] = "other.x";
        values["key"] = "rst.crm";

        var outcome = await InvokeAsync(nameof(ConfigurationHttp.GetConfigurationViewDiff), values);

        outcome.ShouldBeRefused("viewTo");
    }

    // A name parameter of the route without a value is refused, like the null the handler would be bound with.
    [Fact]
    public async Task MissingValue_Is400InvalidName()
    {
        var outcome = await InvokeAsync(KeyValue, new Dictionary<string, object?> { [RouteNames.Organization] = "acme", [RouteNames.View] = "default" });

        outcome.ShouldBeRefused("no project");
    }

    // The route value is read where the worker binds the handler's parameters from; a non-string value is its text.
    [Fact]
    public async Task NonStringValue_IsReadAsText()
    {
        var values = Route("acme", "billing", "default");
        values[RouteNames.Project] = 42;

        (await InvokeAsync(KeyValue, values)).NextRan.ShouldBeTrue();
    }

    // The query parameter "project" of the access audit is not a route value of it: only the route's names are checked.
    [Fact]
    public async Task QueryValueOfTheSameName_IsNotChecked()
    {
        var values = new Dictionary<string, object?> { ["key"] = "acme", [RouteNames.Project] = "Not.A.Name" };

        var outcome = await InvokeAsync(nameof(AccessAuditHttp.GetAccessAudit), values);

        outcome.NextRan.ShouldBeTrue();
    }

    // The anonymous token endpoint answers every refusal as an OAuth invalid_request and checks its segments itself.
    [Fact]
    public async Task MachineTokenEndpoint_IsNotChecked()
    {
        var outcome = await InvokeAsync(nameof(FederationHttp.PostMachineToken), Route("acme.app", "x", view: null));

        outcome.NextRan.ShouldBeTrue();
    }

    // A function without names in its route, and one without a route, never touch the binding data.
    [Theory]
    [InlineData(nameof(AccessHttp.GetCertificateAuthority))]
    [InlineData(nameof(ViewTransferFunctions.ProcessViewTransfer))]
    [InlineData("RenderSwaggerDocument")]
    public async Task FunctionWithoutNames_PassesWithoutBindingData(string function)
    {
        var outcome = await InvokeAsync(function, values: null);

        outcome.NextRan.ShouldBeTrue(function);
    }

    [Fact]
    public void EveryRouteWithAnOrganization_HasItsNamesInTheMap()
    {
        var missing = FunctionTransactionNames.All
            .Where(pair => pair.Value.Template?.Split('/').Contains("{organization}") == true)
            .Where(pair => !RouteNames.Exempt.Contains(pair.Key))
            .Where(pair => !RouteNames.Of(pair.Key).Contains(RouteNames.Organization) || !RouteNames.Of(pair.Key).Contains(RouteNames.Project))
            .Select(pair => pair.Key)
            .ToList();

        missing.ShouldBeEmpty();
        RouteNames.Of(KeyValue).ShouldBe([RouteNames.Organization, RouteNames.Project, RouteNames.View]);
        RouteNames.Of(nameof(ConfigurationHttp.GetConfigurationViewDiff)).ShouldContain(RouteNames.ViewTo);
    }

    [Fact]
    public void ExemptFunctions_AreFunctionsOfTheApiWithAnOrganization()
    {
        foreach (var function in RouteNames.Exempt)
        {
            FunctionTransactionNames.All.TryGetValue(function, out var trigger).ShouldBeTrue(function);
            trigger!.Template!.Split('/').ShouldContain("{organization}", function);
            RouteNames.Of(function).ShouldBeEmpty(function);
        }
    }

    private static Dictionary<string, object?> Route(string organization, string project, string? view)
    {
        var values = new Dictionary<string, object?>
        {
            [RouteNames.Organization] = organization,
            [RouteNames.Project] = project,
            ["key"] = "k",
        };

        if (view is not null)
        {
            values[RouteNames.View] = view;
        }

        return values;
    }

    // Inside ExceptionHandlingMiddleware, as UseApiMiddlewares registers it.
    private static async Task<Outcome> InvokeAsync(string function, IReadOnlyDictionary<string, object?>? values)
    {
        var services = new ServiceCollection()
            .AddSingleton(Options.Create(new WorkerOptions { Serializer = new JsonObjectSerializer() }))
            .BuildServiceProvider();
        var (context, _) = FunctionTestDoubles.CreateRequest(services, method: "PUT");
        context.Definition = new NamedFunctionDefinition(function);
        context.BindingData = values;
        var bindings = ExceptionHandlingMiddlewareTests.BindingsFeature.Create();
        ((TestInvocationFeatures)context.Features).Set(ExceptionHandlingMiddlewareTests.BindingsFeature.FeatureType, bindings);
        var nextRan = false;

        await new ExceptionHandlingMiddleware(NullLogger<ExceptionHandlingMiddleware>.Instance)
            .Invoke(context, inner => new RouteNameMiddleware().Invoke(inner, _ =>
            {
                nextRan = true;
                return Task.CompletedTask;
            }));

        return new Outcome(nextRan, ((ExceptionHandlingMiddlewareTests.BindingsFeature)bindings).InvocationResult as TestHttpResponseData);
    }

    private sealed record Outcome(bool NextRan, TestHttpResponseData? Response)
    {
        public void ShouldBeRefused(string because)
        {
            NextRan.ShouldBeFalse(because);
            var response = Response.ShouldNotBeNull(because);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, because);
            response.Body.Position = 0;
            using var body = JsonDocument.Parse(response.Body);
            body.RootElement.GetProperty(nameof(Models.ErrorResponse.ErrorCode)).GetString().ShouldBe(ErrorCodes.InvalidName, because);
        }
    }
}
