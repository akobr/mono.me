using System.Net.ServerSentEvents;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Runtime.Http;

// A call of an MCP server, as ObservingHttpHandler reads it from the body of a POST: a JSON-RPC request with its method,
// the string params.name of a method that has one (the tool of tools/call, the prompt of prompts/get), and its id. The
// arguments are not kept: they are the test's input, and they can be long or secret.
internal sealed record JsonRpcCall(string Method, string? Tool, JsonNode Id)
{
    // The error of an observation whose event stream ended without the answer to the request.
    public const string NoAnswer = "the stream ended without an answer to the request";

    // A key that is twice in one object fails the parse, so a document that parses is read the same everywhere.
    internal static readonly JsonDocumentOptions StrictJson = new() { AllowDuplicateProperties = false };

    // The name of its observation: the method, and the tool after a space.
    public string Name => Tool is null ? Method : $"{Method} {Tool}";

    // Whether body is a message of JSON-RPC: a JSON object with "jsonrpc": "2.0". Call is the request, or null for a
    // message that is no call: a notification (a method and no id), a request whose id is null (MCP does not allow it),
    // or the client's answer to a request of the server (no method). A body that is no such message is an ordinary POST.
    public static bool TryRead(string body, out JsonRpcCall? call)
    {
        call = null;
        if (ParseObject(body) is not { } message || !IsJsonRpc(message))
        {
            return false;
        }

        if (message["method"] is JsonValue method && method.GetValueKind() == JsonValueKind.String
            && message.TryGetPropertyValue("id", out var id) && id is not null)
        {
            var tool = message["params"] is JsonObject parameters && parameters["name"] is JsonValue name && name.GetValueKind() == JsonValueKind.String
                ? name.GetValue<string>()
                : null;
            call = new JsonRpcCall(method.GetValue<string>(), tool, id.DeepClone());
        }

        return true;
    }

    // The answer to this call in the text of a JSON body: a message without a method whose id equals the request's, as
    // JSON (a string id never equals a number); null when the text is no such message.
    public JsonObject? AnswerIn(string text)
    {
        if (ParseObject(text) is not { } message || !IsJsonRpc(message) || message.ContainsKey("method"))
        {
            return null;
        }

        return message.TryGetPropertyValue("id", out var id) && JsonNode.DeepEquals(id, Id) ? message : null;
    }

    // The answer to this call in an event stream that was read to its end: the data of the first event that is the
    // answer. Other messages, such as a progress notification, are left out.
    public async Task<JsonObject?> AnswerInStreamAsync(byte[] stream, CancellationToken cancellationToken)
    {
        using var events = new MemoryStream(stream, writable: false);
        await foreach (var item in SseParser.Create(events).EnumerateAsync(cancellationToken))
        {
            if (AnswerIn(item.Data) is { } answer)
            {
                return answer;
            }
        }

        return null;
    }

    // The text as a JSON object, or null when it is no JSON object.
    private static JsonObject? ParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text, documentOptions: StrictJson) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsJsonRpc(JsonObject message)
    {
        return message["jsonrpc"] is JsonValue version && version.GetValueKind() == JsonValueKind.String && version.GetValue<string>() == "2.0";
    }
}
