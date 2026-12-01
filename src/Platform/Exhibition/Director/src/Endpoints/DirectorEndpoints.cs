using System.Text.Json;

using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.Visitors;
using _42.Platform.Exhibition.Shared;

using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace _42.Platform.Exhibition.Director.Endpoints;

// The routes of the Director. The three GET routes are for anyone: they take no credential and never look at an
// Authorization header. The two POST routes are a visitor's.
internal static class DirectorEndpoints
{
    // A start names a scenario and nothing else.
    private const long MaxStartBodyBytes = 4 * 1024;

    public static IEndpointRouteBuilder MapDirectorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api");

        api.MapGet("/scenarios", GetScenarios);
        api.MapGet("/stage", GetStage);
        api.MapPost("/runs", StartRunAsync);
        api.MapPost("/runs/{id}/restore", RestoreRunAsync);

        return endpoints;
    }

    private static IResult GetScenarios(HttpContext context, StageDirector stage)
    {
        return Fresh(context, stage.GetScenarios());
    }

    private static IResult GetStage(HttpContext context, StageDirector stage)
    {
        return Fresh(context, stage.GetStage());
    }

    // 201 at once, with the run in Applying: the steps are sent behind the answer, and the SPA follows the run on
    // GET /api/stage.
    private static async Task<IResult> StartRunAsync(HttpContext context, VisitorAuthenticator visitors, StageDirector stage)
    {
        var visitor = await visitors.AuthenticateAsync(context);

        if (visitor.Problem is not null)
        {
            return visitor.Problem;
        }

        var request = await ReadStartAsync(context);

        if (string.IsNullOrWhiteSpace(request?.Scenario))
        {
            return DirectorProblems.InvalidInput();
        }

        var result = stage.Start(request.Scenario, visitor.Visitor!);

        return result.Status switch
        {
            StartStatus.Started => TypedResults.Json(result.Run, statusCode: StatusCodes.Status201Created),
            StartStatus.ScenarioNotFound => DirectorProblems.ScenarioNotFound(),
            StartStatus.PlatformUnavailable => DirectorProblems.PlatformUnavailable(result.Detail),
            StartStatus.StageBusy => DirectorProblems.StageBusy(result.Stage!),
            StartStatus.ScenarioUnavailable => DirectorProblems.ScenarioUnavailable(result.Detail),
            _ => DirectorProblems.Limited(result.Limit!),
        };
    }

    // 202: the restore is on its way, and the answer is the run as it is now.
    private static async Task<IResult> RestoreRunAsync(string id, HttpContext context, VisitorAuthenticator visitors, StageDirector stage)
    {
        var visitor = await visitors.AuthenticateAsync(context);

        if (visitor.Problem is not null)
        {
            return visitor.Problem;
        }

        var result = stage.Restore(id, visitor.Visitor!);

        return result.Status switch
        {
            RestoreStatus.Accepted => TypedResults.Json(result.Run, statusCode: StatusCodes.Status202Accepted),
            RestoreStatus.NotYours => DirectorProblems.NotYours(),
            _ => DirectorProblems.RunNotApplied(),
        };
    }

    // The body is read after the visitor is known, so a caller without a token learns nothing but 401. Null for a
    // body that is not the JSON of a start: the caller's mistake, which is 400 and no line of the log.
    private static async Task<StartRunRequest?> ReadStartAsync(HttpContext context)
    {
        if (!ExhibitionJson.IsContentTypeOf(context.Request))
        {
            return null;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxStartBodyBytes;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<StartRunRequest>(ExhibitionJson.Options, context.RequestAborted);
        }
        catch (Exception exception) when (exception is JsonException or BadHttpRequestException)
        {
            return null;
        }
    }

    // The SPA polls these answers: no cache may answer in the Director's place.
    private static IResult Fresh<TValue>(HttpContext context, TValue value)
    {
        context.Response.Headers.CacheControl = CacheControlHeaderValue.NoStoreString;
        return TypedResults.Json(value);
    }
}
