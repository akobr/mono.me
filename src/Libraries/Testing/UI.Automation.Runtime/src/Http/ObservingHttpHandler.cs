using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;

namespace _42.Testing.UI.Automation.Runtime.Http;

// The handler of TestScope.CreateHttpClient: each call becomes an observation of the scope's output model, of the kind
// http, or mcp for a call of an MCP server (a POST of application/json whose body is a JSON-RPC request; a notification,
// a request whose id is null, which MCP does not allow, and the client's answer to a request of the server are not
// observed). The order of one call: read the request (only such a POST is buffered and read), send it, read the answer
// and observe it, return the answer. What was read is buffered, so the caller reads the same content. Only asynchronous
// calls: a synchronous Send throws, as it would not be observed.
//
// What is read of an answer: a JSON body as JSON (as text when it does not parse), any other text as text, the event
// stream of an MCP call to its end (the message with the request's id: result, or rpcError for an error of JSON-RPC), and
// nothing of another type or of the event stream of anything else (the GET stream of an MCP client does not end; send it
// with HttpCompletionOption.ResponseHeadersRead). A body over 1 MiB is observed as its length (bytes). An observation
// keeps the answer's content type (contentType), also when its body cannot be read, except one of an MCP call with its
// answer of JSON-RPC (result or rpcError) or with an event stream that ended without it. Never kept: the value of any
// other header (one can hold a machine's key), the query, the user info of an address, and the body and the arguments
// of a request; of a JSON-RPC request only its method and tool, in the observation's name.
//
// A failure of the transport fails the call with its own exception, as it would without the observer, and is observed
// as error: a failed send; a request body that breaks while it is buffered (the request is not sent); an answer's body
// that breaks while it is buffered, and the caller's cancellation while it is read (the answer is disposed). A failure
// of the observer itself, such as a charset it cannot decode, never fails the call: its observation has error, and the
// caller reads the same bytes. Nothing is observed, and the call passes through, while the model is off (Output:Enabled,
// a scope that is not recorded) or closed (after the last step). Each observation goes to the step that is open when its
// answer was read.
//
// The limits of reading a body before the call returns, also with ResponseHeadersRead: a JSON or text body that does not
// end, and the event stream of an MCP call that stays open after its answer (MCP lets a server keep it open) or in which
// the server asks the client something (sampling, elicitation), hold the call until its token or HttpClient.Timeout
// (100 s by default) ends it; a body over the 2 GiB of a buffer fails the call.
internal sealed class ObservingHttpHandler(OutputModel output, Uri baseAddress, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    // The longest body an observation keeps; a longer one is observed as its length.
    internal const int MaxBodyLength = 1024 * 1024;

    // The name of a call: the method and the path below the base address (/ and the rest), unescaped and without the
    // query; an address that is not below it keeps its scheme, host, port and path, never its user info (a password can
    // be in it). Build normalizes it as every name.
    internal static string NameOf(HttpRequestMessage request, Uri baseAddress)
    {
        if (request.RequestUri is not { IsAbsoluteUri: true } address)
        {
            var original = request.RequestUri?.OriginalString ?? string.Empty;
            var end = original.IndexOfAny(['?', '#']);
            return $"{request.Method.Method} {Uri.UnescapeDataString(end < 0 ? original : original[..end])}";
        }

        var path = address.AbsolutePath;
        var below = baseAddress.AbsolutePath;
        var sameServer = Uri.Compare(address, baseAddress, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;
        string relative;
        if (sameServer && path.StartsWith(below, StringComparison.Ordinal))
        {
            relative = "/" + path[below.Length..];
        }
        else if (sameServer && string.Equals(path + "/", below, StringComparison.Ordinal))
        {
            relative = "/";
        }
        else
        {
            // Not GetLeftPart: it keeps user:password@.
            relative = address.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        }

        return $"{request.Method.Method} {Uri.UnescapeDataString(relative)}";
    }

    // A synchronous call would pass by the observer (DelegatingHandler hands it to the inner handler), so it is refused,
    // also while nothing is observed: a test behaves the same in every run.
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("The HTTP client of a test scope observes only asynchronous calls: use SendAsync, GetAsync or another asynchronous method in place of Send.");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!output.IsEnabled || output.IsClosed)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var jsonRpc = false;
        JsonRpcCall? call = null;
        string? failure = null;
        if (IsJsonPost(request, out var sent))
        {
            try
            {
                await sent.LoadIntoBufferAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                // The caller's own body broke (or the caller cancelled): what was read of it is lost, so it cannot be
                // sent any more, and the caller gets the exception a send of it would have given.
                Observe(NameOf(request, baseAddress), new JsonObject { ["kind"] = "http", ["error"] = AriaSnapshots.ErrorOf(exception) });
                throw;
            }

            try
            {
                jsonRpc = JsonRpcCall.TryRead(await sent.ReadAsStringAsync(cancellationToken), out call);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // The buffered body cannot be decoded (e.g. an unknown charset): it is sent as it is.
                failure = AriaSnapshots.ErrorOf(exception);
            }
        }

        // A notification, or the client's answer to a request of the server.
        if (jsonRpc && call is null)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var name = call?.Name ?? NameOf(request, baseAddress);
        var kind = call is null ? "http" : "mcp";

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (Exception exception)
        {
            Observe(name, new JsonObject { ["kind"] = kind, ["error"] = AriaSnapshots.ErrorOf(exception) });
            throw;
        }

        var observation = new JsonObject { ["kind"] = kind, ["status"] = (int)response.StatusCode };
        var content = response.Content;
        var mediaType = content.Headers.ContentType?.MediaType;

        // Before the body is read, so an observation whose body fails to buffer or to decode keeps it.
        AddContentType(observation, mediaType);
        if (failure is not null)
        {
            observation["error"] = failure;
        }
        else if (IsRead(mediaType, call))
        {
            byte[] body;
            try
            {
                body = await BufferAsync(content, cancellationToken);
            }
            catch (Exception exception)
            {
                // The body broke while it came, or the caller cancelled: what was read of a stream that cannot seek is
                // lost to the caller, whose own read would have failed with this exception.
                observation["error"] = AriaSnapshots.ErrorOf(exception);
                Observe(name, observation);
                response.Dispose();
                throw;
            }

            try
            {
                await ReadAnswerAsync(observation, call, content, body, cancellationToken);
            }
            catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
            {
                observation["error"] = AriaSnapshots.ErrorOf(exception);
                Observe(name, observation);
                response.Dispose();
                throw;
            }
            catch (Exception exception)
            {
                // The buffered body cannot be decoded or read: the caller reads the same bytes.
                observation["error"] = AriaSnapshots.ErrorOf(exception);
            }
        }

        Observe(name, observation);
        return response;
    }

    private static bool IsJson(string? mediaType)
    {
        return mediaType is not null
            && (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsEventStream(string? mediaType)
    {
        return string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsText(string? mediaType)
    {
        return mediaType is not null && mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) && !IsEventStream(mediaType);
    }

    // Whether the request can be a message of JSON-RPC, so its body is buffered and read: only a POST of
    // application/json (its parameters, such as charset, do not matter).
    private static bool IsJsonPost(HttpRequestMessage request, [NotNullWhen(true)] out HttpContent? content)
    {
        content = request.Method == HttpMethod.Post
            && request.Content is { } body
            && string.Equals(body.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
                ? body
                : null;
        return content is not null;
    }

    // Whether the body of an answer is read: JSON, text, or the event stream of an MCP call. Another type, or an event
    // stream that does not end, passes through unread.
    private static bool IsRead(string? mediaType, JsonRpcCall? call)
    {
        return IsJson(mediaType) || IsText(mediaType) || (IsEventStream(mediaType) && call is not null);
    }

    // The whole body, buffered in the content for the caller. Not by the limit of LoadIntoBufferAsync: over it, it
    // throws, and the part it read is lost for the caller.
    private static async Task<byte[]> BufferAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await content.LoadIntoBufferAsync(cancellationToken);

        // Not ReadAsStreamAsync: the content keeps the stream it returns, so the caller would get it read to its end.
        return await content.ReadAsByteArrayAsync(cancellationToken);
    }

    // What the observation keeps of a body that IsRead and that is buffered whole.
    private static async Task ReadAnswerAsync(JsonObject observation, JsonRpcCall? call, HttpContent content, byte[] body, CancellationToken cancellationToken)
    {
        var mediaType = content.Headers.ContentType?.MediaType;
        var json = IsJson(mediaType);
        var stream = IsEventStream(mediaType);
        if (body.Length > MaxBodyLength)
        {
            observation["bytes"] = body.Length;
            return;
        }

        var text = stream ? null : await content.ReadAsStringAsync(cancellationToken);
        if (call is not null && (json || stream))
        {
            var answer = stream ? await call.AnswerInStreamAsync(body, cancellationToken) : call.AnswerIn(text!);
            if (answer is not null)
            {
                observation.Remove("contentType");
                if (answer["error"] is { } error)
                {
                    observation["rpcError"] = error.DeepClone();
                }
                else
                {
                    observation["result"] = answer["result"]?.DeepClone();
                }

                return;
            }

            if (stream)
            {
                observation.Remove("contentType");
                observation["error"] = JsonRpcCall.NoAnswer;
                return;
            }
        }

        // As in an observation of kind http: also an answer to an MCP call without a message of JSON-RPC, such as a 401.
        observation["body"] = json && TryParseJson(text!, out var document) ? document : text;
    }

    private static void AddContentType(JsonObject observation, string? mediaType)
    {
        if (mediaType is not null)
        {
            observation["contentType"] = mediaType;
        }
    }

    // The text as JSON; false when it does not parse.
    private static bool TryParseJson(string text, out JsonNode? document)
    {
        try
        {
            document = JsonNode.Parse(text, documentOptions: JsonRpcCall.StrictJson);
            return true;
        }
        catch (JsonException)
        {
            document = null;
            return false;
        }
    }

    // Never throws: the call goes on whatever the model does with the observation.
    private void Observe(string name, JsonObject observation)
    {
        try
        {
            output.ObserveCall(name, observation);
        }
        catch (Exception)
        {
            // The model is the observer; a call it cannot keep stays unobserved.
        }
    }
}
