using System.Globalization;
using System.Net;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.ChangeEvents;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.V1;

// The watch of a view's change events (spec 424-49, section 7): a long poll that resumes from a token. The checks come in
// a fixed order: the access first, before anything is read (users need Reader, machines the read scope of every kind
// they ask for), then whether the deployment has change events (501), then the request's own values (400). A page with
// events returns at once; without them the request waits on the instance's head monitor until its wait ends, and then
// answers an empty page with the token it reached. The tokens are sealed (ChangeEventResumeTokenProtector), so a caller
// who does not see every event cannot tell from them whether, or when, the others changed.
public class ChangeEventsHttp
{
    private readonly IAccessService _access;
    private readonly ChangeEventWatcher _watcher;
    private readonly ChangeEventHeadMonitor _monitor;
    private readonly ChangeEventWatchSlots _slots;
    private readonly ChangeEventResumeTokenProtector _tokens;
    private readonly ChangeEventsOptions _options;
    private readonly TimeProvider _timeProvider;

    public ChangeEventsHttp(
        IAccessService access,
        ChangeEventWatcher watcher,
        ChangeEventHeadMonitor monitor,
        ChangeEventWatchSlots slots,
        ChangeEventResumeTokenProtector tokens,
        IOptions<ChangeEventsOptions> options,
        TimeProvider? timeProvider = null)
    {
        _access = access;
        _watcher = watcher;
        _monitor = monitor;
        _slots = slots;
        _tokens = tokens;
        _options = options.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [Function(nameof(WatchChangeEvents))]
    [OpenApiOperation(Definitions.RouteIds.Events.WatchChangeEvents, Definitions.Tags.Events, Description = "Watches the change events of the view: a long poll that answers at once when events after the resume token are there and otherwise waits for them up to wait seconds. Each event is a CloudEvent 1.0 with metadata only (the key, the operation, the cause, the version), never a value. Delivery is at least once: the id of an event is the same for its duplicates, and sequence orders the events of the view. Send the ResumeToken of each page with the next request. A Reader of the project may watch; a machine needs the read scopes of the kinds it watches.")]
    [OpenApiSecurity(Definitions.SecuritySchemas.Manual, SecuritySchemeType.Http, Scheme = OpenApiSecuritySchemeType.Bearer, BearerFormat = Definitions.Others.JWT, Description = Definitions.Descriptions.SecureManual)]
    [OpenApiSecurity(Definitions.SecuritySchemas.Integrated, SecuritySchemeType.OAuth2, Flows = typeof(OAuthFlows))]
    [OpenApiParameter(Definitions.Parameters.Organization, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Organization)]
    [OpenApiParameter(Definitions.Parameters.Project, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.Project)]
    [OpenApiParameter(Definitions.Parameters.View, In = ParameterLocation.Path, Required = true, Type = typeof(string), Description = Definitions.Descriptions.View)]
    [OpenApiParameter(Definitions.Parameters.ResumeToken, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.ResumeToken)]
    [OpenApiParameter(Definitions.Parameters.Types, In = ParameterLocation.Query, Required = false, Type = typeof(string), Description = Definitions.Descriptions.EventTypes)]
    [OpenApiParameter(Definitions.Parameters.Wait, In = ParameterLocation.Query, Required = false, Type = typeof(int), Description = Definitions.Descriptions.WatchWait)]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(ChangeEventPage), Description = Definitions.Descriptions.ResponseChangeEventPage)]
    [OpenApiResponseWithBody(HttpStatusCode.BadRequest, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseBadRequestEvents)]
    [OpenApiResponseWithoutBody(HttpStatusCode.Unauthorized, Description = Definitions.Descriptions.ResponseUnauthorized)]
    [OpenApiResponseWithBody(HttpStatusCode.Forbidden, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseForbiddenEvents)]
    [OpenApiResponseWithBody(HttpStatusCode.Gone, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseGoneResumeToken)]
    [OpenApiResponseWithBody(HttpStatusCode.TooManyRequests, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseTooManyWatches)]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    [OpenApiResponseWithBody(HttpStatusCode.NotImplemented, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseNotImplementedChangeEvents)]
    public async Task<IActionResult> WatchChangeEvents(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Events.V1.Watch)]
        HttpRequestData request,
        string organization,
        string project,
        string view)
    {
        // the kinds asked for decide a machine's scopes; an unknown value is refused after the access check, which then
        // asks for what the caller may read without types
        var typesParsed = ChangeEventTypeFilter.TryParse(request.Query[Definitions.Parameters.Types], out var requested, out var unknownType);
        var (restriction, kinds) = await request.CheckAccessToProjectEventsAsync(
            _access,
            organization,
            project,
            AccountRole.Reader,
            typesParsed ? requested?.Kinds : null);

        if (!_options.Enabled)
        {
            throw new FeatureNotConfiguredException("Change events are not turned on in this deployment.", ErrorCodes.ChangeEventsNotConfigured);
        }

        if (!typesParsed)
        {
            throw new InvalidInputException(
                $"The query parameter '{Definitions.Parameters.Types}' has the unknown value '{unknownType}'. Use the kinds {ChangeEventTypes.AnnotationKind}, {ChangeEventTypes.ConfigurationKind} and {ChangeEventTypes.KeyValueKind}, or short types such as {ChangeEventTypes.ConfigurationChanged}, comma-separated.",
                ErrorCodes.InvalidEventType);
        }

        var token = await ParseResumeTokenAsync(request, organization, project, view);
        var wait = ParseWait(request);
        var query = new ChangeEventWatchQuery
        {
            Organization = organization,
            Project = project,
            View = view,
            After = token?.Sequence ?? 0,
            Types = requested ?? ChangeEventTypeFilter.ForKinds(kinds),
            IsVisible = restriction.IsRestricted ? change => restriction.Allows(change.Subject) : null,
        };

        return new OkObjectResult(await WatchAsync(request, query, isResumed: token is not null, wait));
    }

    private static CancellationToken RequestAborted(HttpRequestData request)
    {
        return request.FunctionContext.GetHttpContext()?.RequestAborted ?? CancellationToken.None;
    }

    // The token of this view, or null without one (also an empty value). One that does not unseal or names another view
    // is 400.
    private async Task<ChangeEventResumeToken?> ParseResumeTokenAsync(HttpRequestData request, string organization, string project, string view)
    {
        var value = request.Query[Definitions.Parameters.ResumeToken];

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var token = await _tokens.TryUnprotectAsync(value.Trim(), request.FunctionContext.CancellationToken);

        if (token is null || !token.IsOf(organization, project, view))
        {
            throw new InvalidInputException(
                $"The query parameter '{Definitions.Parameters.ResumeToken}' is not a resume token of this view. Send the ResumeToken of a page of this view, or none to watch from the head.",
                ErrorCodes.InvalidResumeToken);
        }

        return token;
    }

    // Sealed without the request's token: a request that ended early still answers the position it reached.
    private async Task<ChangeEventPage> PageAsync(IReadOnlyList<ChangeCloudEvent> events, ChangeEventResumeToken resume, long position)
    {
        return new ChangeEventPage { Events = events, ResumeToken = await _tokens.ProtectAsync(resume.At(position), CancellationToken.None) };
    }

    // Whole seconds, DefaultWatchWaitSeconds when missing, capped at MaxWatchWaitSeconds. Anything else is 400.
    private TimeSpan ParseWait(HttpRequestData request)
    {
        var value = request.Query[Definitions.Parameters.Wait];

        if (string.IsNullOrWhiteSpace(value))
        {
            return TimeSpan.FromSeconds(_options.DefaultWatchWaitSeconds);
        }

        if (!long.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            throw new InvalidInputException(
                $"The query parameter '{Definitions.Parameters.Wait}' must be a whole number of seconds, not '{value}'.",
                ErrorCodes.InvalidQuery);
        }

        return TimeSpan.FromSeconds(Math.Min(seconds, _options.MaxWatchWaitSeconds));
    }

    // Reads, and waits on the head monitor while there is nothing to answer, until the wait ends. A read that finds only
    // events the caller does not see waits for the next poll as well, also when more of them are left (HasMore): a watch
    // that scans many such events reads once per poll and holds a slot like any waiting watch, and answers early only
    // with events. The invocation's token is linked with the client's connection: a request that ends early (the client
    // went away, the host drains) answers the position it reached, which nobody may read, without an error.
    private async Task<ChangeEventPage> WatchAsync(HttpRequestData request, ChangeEventWatchQuery query, bool isResumed, TimeSpan wait)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.FunctionContext.CancellationToken, RequestAborted(request));
        var cancellationToken = linked.Token;
        var deadline = _timeProvider.GetUtcNow() + wait;
        var resume = ChangeEventResumeToken.Create(query.Organization, query.Project, query.View, query.After);
        var position = query.After;
        string? consistencyToken = null;
        var mustRead = isResumed;
        var afterPoll = 0L;
        IDisposable? slot = null;

        try
        {
            if (!isResumed)
            {
                // without a token the watch starts at the head: only what happens after the request
                var head = await _watcher.GetHeadAsync(query.Organization, query.Project, query.View, cancellationToken);
                position = head.LastSequence;
                consistencyToken = head.ConsistencyToken;
            }

            while (true)
            {
                if (mustRead)
                {
                    var read = await _watcher.ReadAsync(query with { After = position, ConsistencyToken = consistencyToken }, cancellationToken);
                    position = read.LastSequence;
                    consistencyToken = read.ConsistencyToken ?? consistencyToken;

                    if (read.Events.Count > 0)
                    {
                        return await PageAsync(read.Events, resume, position);
                    }
                }

                var remaining = deadline - _timeProvider.GetUtcNow();

                if (remaining <= TimeSpan.Zero)
                {
                    return await PageAsync([], resume, position);
                }

                if (slot is null)
                {
                    slot = _slots.TryTake(query.Organization, query.Project);

                    if (slot is null)
                    {
                        // a watch without a token gets its first one, at the head it read, so it loses nothing while it
                        // waits for a slot; a watch with one comes back with it
                        if (!isResumed)
                        {
                            return await PageAsync([], resume, position);
                        }

                        throw new TooManyRequestsException(
                            $"This instance already holds {_slots.Limit} waiting watches of the project. Come back with the same resume token later.",
                            ErrorCodes.TooManyWatches,
                            TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling(wait.TotalSeconds))));
                    }
                }

                using var timeout = new CancellationTokenSource(remaining, _timeProvider);
                using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
                ChangeEventHeadObservation observed;

                try
                {
                    observed = await _monitor.WaitAsync(query.Organization, query.Project, query.View, position, afterPoll, waiting.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    return await PageAsync([], resume, position);
                }

                // the poll's session sees at least the head it saw, so the read after it finds those events
                afterPoll = observed.Poll;
                consistencyToken = observed.ConsistencyToken ?? consistencyToken;
                mustRead = true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return await PageAsync([], resume, position);
        }
        finally
        {
            slot?.Dispose();
        }
    }
}
