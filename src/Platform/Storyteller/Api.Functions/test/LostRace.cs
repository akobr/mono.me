using System.Net;
using System.Text.Json;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using Azure.Core.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// A write, delete or restore of a schema or template that lost to concurrent changes on every retry (424-76): the handler
// leaves the service's exception to ExceptionHandlingMiddleware, which answers 409 with ErrorCode Conflict and the
// message, and logs the refusal, so a document that keeps losing shows in the logs.
internal static class LostRace
{
    public static async Task ShouldBeALoggedConflictAsync(Exception race, string? body, Func<TestHttpRequestData, Task<IActionResult>> handler)
    {
        var services = new ServiceCollection()
            .AddSingleton(Options.Create(new WorkerOptions { Serializer = new JsonObjectSerializer() }))
            .AddSingleton(DeletedTargets.Ambient)
            .BuildServiceProvider();
        var request = TestRequests.User("PUT", body, services);
        var context = (TestFunctionContext)request.FunctionContext;
        context.Definition = new ExceptionHandlingMiddlewareTests.HttpFunctionDefinition();
        var bindings = ExceptionHandlingMiddlewareTests.BindingsFeature.Create();
        ((TestInvocationFeatures)context.Features).Set(ExceptionHandlingMiddlewareTests.BindingsFeature.FeatureType, bindings);
        var logger = new CapturingLogger<ExceptionHandlingMiddleware>();

        await new ExceptionHandlingMiddleware(logger).Invoke(context, _ => handler(request));

        var response = ((ExceptionHandlingMiddlewareTests.BindingsFeature)bindings).InvocationResult.ShouldBeOfType<TestHttpResponseData>();
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Body.Position = 0;
        using var json = JsonDocument.Parse(response.Body);
        json.RootElement.GetProperty(nameof(ErrorResponse.ErrorCode)).GetString().ShouldBe(ErrorCodes.Conflict);
        json.RootElement.GetProperty(nameof(ErrorResponse.Message)).GetString().ShouldBe(race.Message);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldBe($"Request rejected with 409 (Conflict): {race.Message}");
    }
}
