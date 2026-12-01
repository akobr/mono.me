using System.Text.Json;
using System.Text.RegularExpressions;

using _42.Platform.Exhibition.Shared;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace _42.Platform.Exhibition.Apps.Shared;

// The actions of an application, each a POST /api/tenants/{key}/{name}. An action takes a fixed input: the id of
// something on a list of the application or of the tenant's settings, never a text that a visitor wrote.
public sealed partial class ActionMap<TSettings, TState>
    where TSettings : class
    where TState : class
{
    // An input is one or two ids. A body beyond this is not one.
    private const long MaxBodyBytes = 16 * 1024;

    private readonly List<ActionRoute<TSettings, TState>> _routes = [];

    internal ActionMap()
    {
    }

    internal IReadOnlyList<ActionRoute<TSettings, TState>> Routes => _routes;

    // An action with a JSON body, as { "category": "…" }. The body is read after the tenant, its status and the
    // session were checked; one that does not read as TRequest is 400 InvalidInput. A member that the body leaves out
    // is null: the action answers Invalid for it.
    public void Map<TRequest>(string name, Func<ActionContext<TSettings, TState>, TRequest, ActionOutcome<TState>> action)
        where TRequest : class
    {
        ArgumentNullException.ThrowIfNull(action);

        Add(name, async context =>
        {
            if (await ReadAsync<TRequest>(context).ConfigureAwait(false) is not { } request)
            {
                return null;
            }

            return actionContext => action(actionContext, request);
        });
    }

    // An action without an input. A body is not read.
    public void Map(string name, Func<ActionContext<TSettings, TState>, ActionOutcome<TState>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Add(name, _ => Task.FromResult<Func<ActionContext<TSettings, TState>, ActionOutcome<TState>>?>(action));
    }

    // Null for a body that is not the input: the caller's mistake, which is 400 and no line of the log. An action takes
    // no credential, so anyone can send such a body as often as the rate limit allows, and an exception that leaves
    // the endpoint is written to the log with its text and stack. The log has a daily cap.
    private static async Task<TRequest?> ReadAsync<TRequest>(HttpContext context)
        where TRequest : class
    {
        if (!ExhibitionJson.IsContentTypeOf(context.Request))
        {
            return null;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxBodyBytes;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<TRequest>(ExhibitionJson.Options, context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is JsonException or BadHttpRequestException)
        {
            // Not JSON, or not the JSON of this action (JsonException); or the server refused to read the body, as
            // one over the limit (BadHttpRequestException). Nothing of what was sent is logged or answered.
            return null;
        }
    }

    private void Add(string name, Func<HttpContext, Task<Func<ActionContext<TSettings, TState>, ActionOutcome<TState>>?>> bind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!ActionName().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is no name of an action: lower-case letters, digits and dashes, as leave-requests.", nameof(name));
        }

        if (_routes.Any(route => route.Name == name))
        {
            throw new ArgumentException($"The action '{name}' is mapped already.", nameof(name));
        }

        _routes.Add(new ActionRoute<TSettings, TState>(name, bind));
    }

    [GeneratedRegex(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex ActionName();
}
