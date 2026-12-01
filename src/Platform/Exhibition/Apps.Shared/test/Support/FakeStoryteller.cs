using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Configuring;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// The Storyteller API on a real port, answering from the stage: the routes that the Hosting library calls for a
// catalog list (the annotation of the ancestor, the list of its descendants, a point read of each one) and for a
// document (the resolved configuration, with a weak ETag and If-None-Match as the API has them). It takes no
// credential. A test can make it fail, hold or slow its answers, and it counts every call by route and key.
internal sealed class FakeStoryteller : IAsyncDisposable
{
    // The kinds of routes, as the calls name them.
    public const string AnnotationRoute = "annotation";
    public const string ListRoute = "list";
    public const string ResolvedRoute = "resolved";
    public const string EffectiveRoute = "effective";

    // What the body of a failure holds, and what no answer of an application may ever hold.
    public const string FailureText = "System.InvalidOperationException: the anvil fell on the connection string";
    public const string FailureStackTrace = "   at _42.Platform.Storyteller.Internals.SecretSauce.Boil() in D:\\src\\SecretSauce.cs:line 42";
    public const string FailureHint = "Check the fuse box in the third basement.";

    private static readonly IReadOnlyDictionary<string, AnnotationType> Lists = new Dictionary<string, AnnotationType>(StringComparer.Ordinal)
    {
        ["usages"] = AnnotationType.Usage,
        ["contexts"] = AnnotationType.Context,
        ["units"] = AnnotationType.Unit,
        ["executions"] = AnnotationType.Execution,
        ["units-of-execution"] = AnnotationType.UnitOfExecution,
    };

    private readonly WebApplication _application;
    private readonly ConcurrentQueue<FakeStorytellerCall> _calls = new();

    private volatile Failure? _failure;
    private volatile TaskCompletionSource? _hold;
    private volatile string? _holdRoute;
    private int _held;

    private FakeStoryteller(WebApplication application, ExhibitStage stage, TimeProvider clock)
    {
        _application = application;
        Stage = stage;
        Clock = clock;
    }

    public ExhibitStage Stage { get; }

    // The time of the answers: the status of an annotation, and the clock of the JSON-e bindings.
    public TimeProvider Clock { get; }

    // The API base, /api included, as STORYTELLER_ENDPOINT takes it.
    public string Endpoint => $"{_application.Urls.Single()}/api";

    // Every answer waits this long first.
    public TimeSpan Delay { get; set; }

    // Every call so far, in the order they were answered.
    public IReadOnlyList<FakeStorytellerCall> Calls => [.. _calls];

    // The requests that wait for Release now.
    public int Held => Volatile.Read(ref _held);

    public static async Task<FakeStoryteller> StartAsync(ExhibitStage stage, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(clock);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var application = builder.Build();
        var fake = new FakeStoryteller(application, stage, clock);
        var api = application.MapGroup("/api/v1/{organization}/{project}/{view}");

        api.MapGet("/annotations/{key}", (string key, bool? includeInactive, HttpContext context) =>
            fake.RespondAsync(context, AnnotationRoute, key, () => fake.ReadAnnotation(key, includeInactive == true)));
        api.MapGet("/annotations/{key}/{descendants}", (string key, string descendants, bool? includeInactive, HttpContext context) =>
            fake.RespondAsync(context, ListRoute, key, () => fake.ReadList(key, descendants, includeInactive == true)));
        api.MapGet("/configuration/{key}/resolved", (string key, HttpContext context) =>
            fake.RespondAsync(context, ResolvedRoute, key, () => fake.ReadResolvedAsync(key)));
        api.MapGet("/configuration/{key}", (string key, HttpContext context) =>
            fake.RespondAsync(context, EffectiveRoute, key, () => fake.ReadEffective(key)));

        await application.StartAsync();
        return fake;
    }

    // The calls of a kind of route, of one key or of all.
    public int Count(string route, string? key = null)
    {
        return _calls.Count(call => call.Route == route && (key is null || call.Key == key));
    }

    public void ClearCalls()
    {
        _calls.Clear();
    }

    // Every call answers 500 with an exception text and a stack trace in its body, as a service that broke.
    public void FailEverything()
    {
        Fail(StatusCodes.Status500InternalServerError, "InternalError");
    }

    // The calls that match (all, without a match) answer the status: a body with the error code, or none without one.
    public void Fail(int status, string? errorCode = null, Func<string, string, bool>? when = null)
    {
        _failure = new Failure(status, errorCode, when);
    }

    public void Recover()
    {
        _failure = null;
    }

    // From now on a request waits until Release: every one, or the ones of a kind of route.
    public void Hold(string? route = null)
    {
        _holdRoute = route;
        _hold ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Release()
    {
        var hold = _hold;
        _hold = null;
        hold?.TrySetResult();
    }

    // Waits until that many requests are held, for a test of reads that share one request.
    public async Task WaitForHeldAsync(int count, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        while (Held < count)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Release();
        await _application.DisposeAsync();
    }

    private static Answer Missing()
    {
        // The API answers a missing annotation or configuration without a body.
        return new Answer(StatusCodes.Status404NotFound, null, null);
    }

    private static JObject Error(string errorCode, string message, string? hint = null)
    {
        var error = new JObject { ["ErrorCode"] = errorCode, ["Message"] = message };

        if (hint is not null)
        {
            error["Hint"] = hint;
        }

        return error;
    }

    // A weak tag over the body, so the same document has the same tag in every run.
    private static string TagOf(string body)
    {
        return $"W/\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))[..32].ToLowerInvariant()}\"";
    }

    // As the API: every listed tag counts, the comparison is weak, and a header that is no list of tags is ignored.
    private static bool Matches(HttpRequest request, string tag)
    {
        return EntityTagHeaderValue.TryParseStrictList([.. request.Headers.IfNoneMatch.OfType<string>()], out var listed)
            && EntityTagHeaderValue.TryParse(tag, out var current)
            && listed.Any(sent => sent.Equals(EntityTagHeaderValue.Any) || sent.Compare(current, useStrongComparison: false));
    }

    private async Task RespondAsync(HttpContext context, string route, string key, Func<Task<Answer>> read)
    {
        var answer = await AnswerAsync(context, route, key, read);
        _calls.Enqueue(new FakeStorytellerCall(route, key, answer.Status, context.Request.Headers.Authorization.Count > 0));

        var response = context.Response;
        response.StatusCode = answer.Status;

        if (answer.Tag is not null)
        {
            response.Headers.ETag = answer.Tag;
            response.Headers.CacheControl = "private, no-cache";
        }

        if (answer.Body is not null)
        {
            response.ContentType = "application/json";
            await response.WriteAsync(answer.Body, context.RequestAborted);
        }
    }

    private Task RespondAsync(HttpContext context, string route, string key, Func<Answer> read)
    {
        return RespondAsync(context, route, key, () => Task.FromResult(read()));
    }

    private async Task<Answer> AnswerAsync(HttpContext context, string route, string key, Func<Task<Answer>> read)
    {
        if (_hold is { } hold && (_holdRoute is null || _holdRoute == route))
        {
            Interlocked.Increment(ref _held);

            try
            {
                await hold.Task.WaitAsync(context.RequestAborted);
            }
            finally
            {
                Interlocked.Decrement(ref _held);
            }
        }

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, context.RequestAborted);
        }

        if (_failure is { } failure && failure.When?.Invoke(route, key) != false)
        {
            return failure.ErrorCode is null
                ? new Answer(failure.Status, null, null)
                : new Answer(failure.Status, Error(failure.ErrorCode, $"{FailureText}\n{FailureStackTrace}", FailureHint).ToString(Formatting.None), null);
        }

        var values = context.Request.RouteValues;

        if (!string.Equals(values["organization"] as string, Stage.Organization, StringComparison.Ordinal)
            || !string.Equals(values["project"] as string, Stage.Project, StringComparison.Ordinal)
            || !string.Equals(values["view"] as string, Stage.View, StringComparison.Ordinal))
        {
            return Missing();
        }

        try
        {
            var answer = await read();

            return answer.Tag is not null && Matches(context.Request, answer.Tag)
                ? new Answer(StatusCodes.Status304NotModified, null, answer.Tag)
                : answer;
        }
        catch (Exception exception) when (exception is NotFoundException or ConfigurationNotFoundException)
        {
            return Missing();
        }
        catch (BindingEvaluationException exception)
        {
            return new Answer(StatusCodes.Status422UnprocessableEntity, Error("binding.evaluation", exception.Message).ToString(Formatting.None), null);
        }
    }

    private Answer ReadAnnotation(string key, bool includeInactive)
    {
        var annotation = Stage.GetAnnotation(key);

        if (!includeInactive && Stage.GetStatus(key, Clock.GetUtcNow()) != AnnotationStatus.Active)
        {
            return new Answer(StatusCodes.Status404NotFound, Error("AnnotationInactive", $"The annotation '{key}' is not active.").ToString(Formatting.None), null);
        }

        return new Answer(StatusCodes.Status200OK, annotation.ToString(Formatting.None), $"\"{Stage.GetAnnotationRevision(key)}\"");
    }

    // One page with every descendant of the type under the annotation, as the API lists them: the active ones, or all.
    private Answer ReadList(string key, string descendants, bool includeInactive)
    {
        Stage.GetAnnotation(key);

        if (!Lists.TryGetValue(descendants, out var type) || !AnnotationKey.TryParse(key, out var ancestor))
        {
            return Missing();
        }

        var now = Clock.GetUtcNow();
        var annotations = Stage.AnnotationKeys
            .Where(listed => AnnotationKey.TryParse(listed, out var listedKey) && listedKey.Type == type && listedKey.IsDescendantOf(ancestor))
            .Where(listed => includeInactive || Stage.GetStatus(listed, now) == AnnotationStatus.Active)
            .Select(Stage.GetAnnotation)
            .ToList();

        var body = new JObject { ["Annotations"] = new JArray(annotations), ["Count"] = annotations.Count };
        return new Answer(StatusCodes.Status200OK, body.ToString(Formatting.None), null);
    }

    private async Task<Answer> ReadResolvedAsync(string key)
    {
        var body = new JObject
        {
            ["AnnotationKey"] = key,
            ["Version"] = Stage.GetVersion(key),
            ["Content"] = await Stage.ResolveAsync(key, Clock.GetUtcNow()),
        }.ToString(Formatting.None);

        return new Answer(StatusCodes.Status200OK, body, TagOf(body));
    }

    private Answer ReadEffective(string key)
    {
        var body = new JObject
        {
            ["AnnotationKey"] = key,
            ["Version"] = Stage.GetVersion(key),
            ["Content"] = Stage.GetEffectiveConfiguration(key),
        }.ToString(Formatting.None);

        return new Answer(StatusCodes.Status200OK, body, TagOf(body));
    }

    private sealed record Answer(int Status, string? Body, string? Tag);

    // When: by the route's kind and the key; null fails every call.
    private sealed record Failure(int Status, string? ErrorCode, Func<string, string, bool>? When);
}
