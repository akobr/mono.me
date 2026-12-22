using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Platform.Automation.Shared.Steps;

// Reads of the Storyteller API over HTTP. api: a client whose base address is the API with /api (TestScope.CreateHttpClient).
// A step class does what a user does and never narrates: the test calls Step(n, "…"), then the method.
public sealed class ConfigurationApiSteps(HttpClient api)
{
    // How much of an answer's body a failure shows.
    private const int ShownBody = 500;

    // GET v1/{organization}/{project}/{view}/configuration/{key}/resolved as a machine (Authorization: ApiKey <key>), and
    // returns "Content" of the answer, detached from it, so the caller can put it into another document. Throws an
    // HttpRequestException with the path, the status and the first 500 characters of the body when the status is not 200
    // or the answer has no object in "Content".
    public async Task<JsonObject> ReadResolvedAsync(string organization, string project, string view, string key, string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        // The key goes on the request, not on the client: a journey may act as more than one machine.
        var path = $"v1/{Escape(organization)}/{Escape(project)}/{Escape(view)}/configuration/{Escape(key)}/resolved";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("ApiKey", apiKey);
        using var response = await api.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw Failure(path, response.StatusCode, body, "the status is not 200");
        }

        JsonNode? content;
        try
        {
            content = JsonNode.Parse(body)?["Content"];
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Not JSON, or JSON that is no object (the indexer of an array or a value throws).
            throw Failure(path, response.StatusCode, body, "the answer is not a JSON object");
        }

        if (content is not JsonObject document)
        {
            throw Failure(path, response.StatusCode, body, "the answer has no object in \"Content\"");
        }

        // Its parent is the answer: a node can have one parent only.
        document.Parent!.AsObject().Remove("Content");
        return document;
    }

    private static string Escape(string segment)
    {
        return Uri.EscapeDataString(segment);
    }

    private static HttpRequestException Failure(string path, HttpStatusCode status, string body, string why)
    {
        var shown = body.Length > ShownBody ? $"{body[..ShownBody]}…" : body;
        return new HttpRequestException($"GET {path} gave {(int)status} ({status}): {why}. The body: {shown}", null, status);
    }
}
