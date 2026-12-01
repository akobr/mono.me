using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Shared;
using _42.Platform.Storyteller;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// The endpoints that every application has, and its actions:
//
//   GET  /                                    who answers, without a read of the platform
//   GET  /api/app                             the application, its Solution, where it reads, how often, its choices
//   GET  /api/tenants                         every tenant with its settings and the visitor's state
//   GET  /api/tenants/{key}/configuration     the resolved document of a tenant as the application read it
//   POST /api/tenants/{key}/{action}          an action of the application
//
// A key is matched exactly against the directory, so a caller never chooses what the platform is asked for. The
// header X-Exhibition-Session names the visitor: optional on a GET, required on a POST.
internal sealed class AppEndpoints<TSettings, TState> : IAppEndpoints
    where TSettings : class
    where TState : class
{
    private const string StartedAtMember = "startedAt";

    // The member of the problem TenantInactive that says what the tenant is. "status" is the problem's own.
    private const string TenantStatusMember = "tenantStatus";

    private readonly ExhibitionApp<TSettings, TState> _app;
    private readonly ExhibitionAppInfo _info;
    private readonly StagePlatform _platform;
    private readonly StageWatch _stage;
    private readonly TenantDirectory _directory;
    private readonly ConfigurationSnapshots _snapshots;
    private readonly SessionStore<TState> _sessions;
    private readonly ExhibitionRefreshOptions _refresh;
    private readonly TimeProvider _time;

    public AppEndpoints(
        ExhibitionApp<TSettings, TState> app,
        ExhibitionAppInfo info,
        StagePlatform platform,
        StageWatch stage,
        TenantDirectory directory,
        ConfigurationSnapshots snapshots,
        SessionStore<TState> sessions,
        IOptions<ExhibitionRefreshOptions> refresh,
        TimeProvider time)
    {
        _app = app;
        _info = info;
        _platform = platform;
        _stage = stage;
        _directory = directory;
        _snapshots = snapshots;
        _sessions = sessions;
        _refresh = refresh.Value;
        _time = time;
    }

    public void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapExhibitionRoot(_info.Name, _info.SolutionKey);
        endpoints.MapGet("/api/app", GetAppAsync);
        endpoints.MapGet("/api/tenants", GetTenantsAsync);
        endpoints.MapGet("/api/tenants/{key}/configuration", GetConfigurationAsync);

        var actions = new ActionMap<TSettings, TState>();
        _app.MapActions(actions);

        foreach (var route in actions.Routes)
        {
            endpoints.MapPost($"/api/tenants/{{key}}/{route.Name}", (string key, HttpContext context) => RunAsync(route, key, context));
        }
    }

    private static IResult TenantNotFound()
    {
        return ExhibitionProblem.Result(StatusCodes.Status404NotFound, ExhibitionAppErrorCodes.TenantNotFound, "No tenant of this application has that key.");
    }

    // The application does not work for an AppUsage that is not in effect. The problem says what the tenant is, so the
    // SPA shows it without another call.
    private static IResult TenantInactive(AnnotationStatus status)
    {
        var detail = status switch
        {
            AnnotationStatus.Disabled => "This AppUsage is disabled. The application does not work for it until somebody enables it again.",
            AnnotationStatus.Scheduled => "This AppUsage has not started yet. The application waits for its first day.",
            _ => "This AppUsage has expired. The application does not work for it any more.",
        };

        return ExhibitionProblem.Result(
            StatusCodes.Status409Conflict,
            ExhibitionAppErrorCodes.TenantInactive,
            detail,
            new Dictionary<string, object?> { [TenantStatusMember] = status });
    }

    private static IResult Invalid(string detail)
    {
        return ExhibitionProblem.Result(StatusCodes.Status400BadRequest, ExhibitionErrorCodes.InvalidInput, detail);
    }

    // Whatever the platform answered, a caller gets 503 with the fixed text of the failure.
    private static IResult Unavailable(PlatformFailure failure)
    {
        return ExhibitionProblem.Result(StatusCodes.Status503ServiceUnavailable, ExhibitionErrorCodes.PlatformUnavailable, failure.Message);
    }

    // The session of the caller: one GUID in its usual form. Without the header there is none, which only a GET
    // allows. Anything else is a problem.
    private static bool TryReadSession(HttpContext context, bool isRequired, out Guid? session, out IResult? problem)
    {
        session = null;
        problem = null;

        var values = context.Request.Headers[ExhibitionHeaders.Session];

        if (values.Count == 0)
        {
            if (isRequired)
            {
                problem = Invalid($"An action needs the header {ExhibitionHeaders.Session} with a GUID.");
            }

            return !isRequired;
        }

        if (values.Count == 1 && Guid.TryParseExact(values[0], "D", out var id))
        {
            session = id;
            return true;
        }

        problem = Invalid($"The header {ExhibitionHeaders.Session} must be one GUID, as 0f8fad5b-d9cb-469f-a165-70867728950e.");
        return false;
    }

    private async Task<IResult> GetAppAsync(CancellationToken cancellationToken)
    {
        try
        {
            var directory = await _directory.GetAsync(cancellationToken);

            // A directory was read, so the platform is set up and has its scope.
            return TypedResults.Ok(new AppAnswer(
                _info.Name,
                directory.Solution,
                _platform.Scope!,
                new AppAnswer.RefreshView(_stage.IsLive, _refresh.Live.Configuration.TotalSeconds, _refresh.Idle.Configuration.TotalSeconds),
                _info.Choices,
                _time.GetUtcNow()));
        }
        catch (PlatformUnavailableException exception)
        {
            return Unavailable(exception.Failure);
        }
    }

    private async Task<IResult> GetTenantsAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!TryReadSession(context, isRequired: false, out var session, out var problem))
        {
            return problem!;
        }

        try
        {
            // The list first, then the configurations of its tenants, all at once. Each of the two waits has its own
            // budget (Exhibition:Refresh:WaitBudget), so a platform that is away holds this request for two budgets
            // at most, and only when the list and the configurations are due together.
            var directory = await _directory.GetAsync(cancellationToken);
            var tenants = await Task.WhenAll(directory.Tenants.Select(tenant => ViewAsync(tenant, session, cancellationToken)));

            return TypedResults.Ok(new TenantsAnswer(tenants, _stage.IsLive, _time.GetUtcNow()));
        }
        catch (PlatformUnavailableException exception)
        {
            return Unavailable(exception.Failure);
        }
    }

    private async Task<IResult> GetConfigurationAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            if (await _directory.FindAsync(key, cancellationToken) is not { } tenant)
            {
                return TenantNotFound();
            }

            var read = await _snapshots.GetAsync(tenant.Key, cancellationToken) ?? ConfigurationRead.None;

            return read.Snapshot is { } snapshot
                ? TypedResults.Ok(new ConfigurationAnswer(tenant.Key, snapshot.Version, snapshot.Etag, snapshot.ReadAt, read.IsStale, snapshot.Json, _time.GetUtcNow()))
                : Unavailable(read.Failure ?? PlatformFailure.Unavailable);
        }
        catch (PlatformUnavailableException exception)
        {
            return Unavailable(exception.Failure);
        }
    }

    // The checks run in this order, and each one ends the request: the tenant (404), its status (409), the session
    // (400), the input (400), the tenant's settings (503). Only then the action runs, with the visitor's state.
    private async Task<IResult> RunAsync(ActionRoute<TSettings, TState> route, string key, HttpContext context)
    {
        try
        {
            if (await _directory.FindAsync(key, context.RequestAborted) is not { } tenant)
            {
                return TenantNotFound();
            }

            // The status is checked before the body is read, so it has a reading of the clock of its own. The time
            // of the action is read later, when the action runs.
            var status = tenant.GetStatus(_time.GetUtcNow());

            if (status != AnnotationStatus.Active)
            {
                return TenantInactive(status);
            }

            if (!TryReadSession(context, isRequired: true, out var session, out var problem))
            {
                return problem!;
            }

            if (await route.Bind(context) is not { } action)
            {
                return Invalid("The body is not the JSON that this action takes.");
            }

            var (read, settings) = await ReadAsync(tenant, context.RequestAborted);

            if (settings is null)
            {
                return Unavailable(read.Failure ?? PlatformFailure.Unavailable);
            }

            // Only an action that is done puts a state: a refusal and a wrong input leave the session as it was, and
            // start none.
            //
            // The time of the action is the store's reading of the clock: taken after the waits for the body and the
            // settings, and the start of a session that the action starts. So startedAt, a time that the action
            // writes (a ticket's createdAt) and now are one moment in an answer.
            ActionOutcome<TState>? outcome = null;
            DateTimeOffset now = default;
            var state = _sessions.Change(session!.Value, tenant.Key, _app.EmptyState(tenant), (current, moment) =>
            {
                now = moment;
                outcome = action(new ActionContext<TSettings, TState>(tenant, settings.Common, settings.Own, current, moment));
                return (outcome as ActionOutcome<TState>.Done)?.State;
            });

            return outcome switch
            {
                ActionOutcome<TState>.Done done => TypedResults.Ok(new ActionAnswer(
                    ActionAnswer.Kind.Done,
                    JsonSerializer.SerializeToNode(done.Result, done.Result.GetType(), SettingsJson.Options),
                    null,
                    ToJson(tenant, state),
                    now)),
                ActionOutcome<TState>.Refused refused => TypedResults.Ok(new ActionAnswer(ActionAnswer.Kind.Refused, null, refused.Reason, ToJson(tenant, state), now)),
                ActionOutcome<TState>.Invalid invalid => Invalid(invalid.Detail),
                _ => throw new InvalidOperationException($"The action '{route.Name}' of '{_info.Name}' answered nothing."),
            };
        }
        catch (PlatformUnavailableException exception)
        {
            return Unavailable(exception.Failure);
        }
    }

    private async Task<TenantView> ViewAsync(Tenant tenant, Guid? session, CancellationToken cancellationToken)
    {
        var (read, settings) = await ReadAsync(tenant, cancellationToken);
        var state = session is { } id ? _sessions.Find(id, tenant.Key) : null;

        return new TenantView(
            tenant.Key,
            tenant.Company,
            tenant.Application,
            tenant.Department,
            tenant.Title,
            tenant.GetStatus(_time.GetUtcNow()),
            tenant.Labels,
            ReadView.Of(read),
            settings?.Json,
            ToJson(tenant, state));
    }

    // The tenant's configuration and what the application makes of it; no settings without a snapshot. A document that
    // the application reads besides the tenant's own gets an empty reader while it has no snapshot.
    private async Task<(ConfigurationRead Read, TenantSettings? Settings)> ReadAsync(Tenant tenant, CancellationToken cancellationToken)
    {
        var extraKeys = _app.ExtraKeys(tenant);
        var own = _snapshots.GetAsync(tenant.Key, cancellationToken);
        var extras = extraKeys.Select(key => _snapshots.GetAsync(key, cancellationToken)).ToList();

        await Task.WhenAll(extras.Append(own));

        var read = await own ?? ConfigurationRead.None;

        if (read.Snapshot is not { } snapshot)
        {
            return (read, null);
        }

        var readers = new Dictionary<string, ConfigurationReader>(StringComparer.Ordinal);
        PlatformFailure? missed = null;

        for (var index = 0; index < extraKeys.Count; index++)
        {
            var extra = await extras[index];

            readers[extraKeys[index]] = new ConfigurationReader(extra?.Snapshot?.Content);
            missed ??= extra?.Failure;
        }

        // The settings come from every document that the application reads for the tenant, and the tenant has one
        // read to show. So when one of the other documents could not be read, the tenant is stale with that failure,
        // though its own document is fresh: a part of its settings is old or missing.
        if (read.Failure is null && missed is not null)
        {
            read = read with { Failure = missed };
        }

        var configuration = new ConfigurationReader(snapshot.Content);
        var common = CommonSettings.Read(configuration, _app.DefaultBrandColor);
        var settings = _app.ReadSettings(tenant, configuration, readers);

        return (read, new TenantSettings(common, settings, SettingsJson.Merge(common, settings)));
    }

    // The state as it is answered: when the visitor's first action started it, then the members of the application's
    // state. A visitor without a state gets the empty one, with startedAt null.
    private JsonObject ToJson(Tenant tenant, SessionState<TState>? session)
    {
        var json = new JsonObject
        {
            [StartedAtMember] = session is null ? null : JsonSerializer.SerializeToNode(session.StartedAt, ExhibitionJson.Options),
        };

        var state = JsonSerializer.SerializeToNode(session?.State ?? _app.EmptyState(tenant), ExhibitionJson.Options) as JsonObject;

        foreach (var (name, value) in state ?? new JsonObject())
        {
            json.Add(name, value?.DeepClone());
        }

        return json;
    }

    private sealed record TenantSettings(CommonSettings Common, TSettings Own, JsonObject Json);
}
