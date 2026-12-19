using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Azure.Core;
using Azure.Core.Pipeline;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// The Blob service of the account "account" in memory, as the SDK's transport: Put Blob (a block blob, with
// If-None-Match: * refused by 409 BlobAlreadyExists when the blob exists, as the service does), List Blobs (by prefix, in
// pages of PageSize or maxresults, with metadata for include=metadata, in any case as the service takes it) and Get Blob (with a range). A container it does not have answers
// 404 ContainerNotFound. Each request is recorded, with its body.
internal sealed class FakeBlobService : HttpPipelineTransport
{
    public const string Account = "account";

    public const string Endpoint = "https://account.blob.core.windows.net";

    private readonly Lock gate = new();
    private readonly SortedDictionary<string, FakeBlob> blobs = new(StringComparer.Ordinal);
    private int version;

    public FakeBlobService(params string[] containers)
    {
        foreach (var container in containers.Length == 0 ? ["recordings"] : containers)
        {
            Containers.Add(container);
        }
    }

    public HashSet<string> Containers { get; } = new(StringComparer.Ordinal);

    public List<RecordedRequest> Requests { get; } = [];

    // The most blobs a page of a listing has when the request names no maxresults.
    public int PageSize { get; set; } = 5000;

    // The error that every put answers instead of storing, its status and error code: e.g. 412 ConditionNotMet for the
    // commit of blocks whose blob appeared meanwhile, or 409 ContainerBeingDeleted; none when null.
    public (int Status, string Code)? PutError { get; set; }

    public DateTimeOffset Now { get; set; } = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    public static IReadOnlyDictionary<string, string> ParseQuery(Uri uri)
    {
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = parameter.IndexOf('=', StringComparison.Ordinal);
            var name = separator < 0 ? parameter : parameter[..separator];
            var value = separator < 0 ? string.Empty : parameter[(separator + 1)..];
            query[Uri.UnescapeDataString(name)] = Uri.UnescapeDataString(value.Replace('+', ' '));
        }

        return query;
    }

    public void Add(string container, string name, string content, string? contentType = "text/plain", IReadOnlyDictionary<string, string>? metadata = null)
    {
        lock (gate)
        {
            Store(container, name, Encoding.UTF8.GetBytes(content), contentType, metadata);
        }
    }

    public FakeBlob? Find(string container, string name)
    {
        lock (gate)
        {
            return blobs.GetValueOrDefault(Key(container, name));
        }
    }

    public override Request CreateRequest()
    {
        return new FakeRequest();
    }

    public override void Process(HttpMessage message)
    {
        message.Response = Answer(message.Request, message.CancellationToken);
    }

    public override ValueTask ProcessAsync(HttpMessage message)
    {
        Process(message);
        return ValueTask.CompletedTask;
    }

    private static string Key(string container, string name)
    {
        return $"{container}/{name}";
    }

    private static FakeResponse Error(int status, string code, string message)
    {
        var body = new XDocument(new XElement("Error", new XElement("Code", code), new XElement("Message", $"{message}\nRequestId:00000000-0000-0000-0000-000000000000")));
        return Xml(new FakeResponse(status, message), body).WithHeader("x-ms-error-code", code);
    }

    private static FakeResponse Xml(FakeResponse response, XDocument document)
    {
        var content = Encoding.UTF8.GetBytes(document.Declaration + document.ToString(SaveOptions.DisableFormatting));
        response.ContentStream = new MemoryStream(content);
        return response
            .WithHeader("Content-Type", "application/xml")
            .WithHeader("Content-Length", content.Length.ToString(CultureInfo.InvariantCulture));
    }

    private static string Http(DateTimeOffset time)
    {
        return time.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture);
    }

    private static byte[] Body(Request request, CancellationToken cancellationToken)
    {
        if (request.Content is null)
        {
            return [];
        }

        using var buffer = new MemoryStream();
        request.Content.WriteTo(buffer, cancellationToken);
        return buffer.ToArray();
    }

    private FakeResponse Answer(Request request, CancellationToken cancellationToken)
    {
        var uri = request.Uri.ToUri();
        var headers = request.Headers.ToDictionary(header => header.Name, header => header.Value, StringComparer.OrdinalIgnoreCase);
        var recorded = new RecordedRequest(request.Method.Method, uri, headers, Body(request, cancellationToken));

        lock (gate)
        {
            Requests.Add(recorded);

            var container = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/').Split('/', 2)[0]);
            var name = recorded.BlobName;
            var query = ParseQuery(uri);
            if (!Containers.Contains(container))
            {
                return Error(404, "ContainerNotFound", "The specified container does not exist.");
            }

            var response = (recorded.Method, name.Length > 0) switch
            {
                ("GET", false) when query.GetValueOrDefault("restype") == "container" && query.GetValueOrDefault("comp") == "list" => List(container, query),
                ("PUT", true) when !query.ContainsKey("comp") => Put(container, name, recorded),
                ("GET", true) => Get(container, name, recorded),
                _ => Error(400, "UnsupportedHttpVerb", "The fake Blob service does not answer this request."),
            };

            response.ClientRequestId = request.ClientRequestId;
            return response
                .WithHeader("x-ms-client-request-id", request.ClientRequestId)
                .WithHeader("x-ms-request-id", Guid.NewGuid().ToString())
                .WithHeader("x-ms-version", recorded.Header("x-ms-version") ?? "2025-11-05");
        }
    }

    private FakeResponse Put(string container, string name, RecordedRequest request)
    {
        if (request.Header("x-ms-blob-type") != "BlockBlob")
        {
            return Error(400, "InvalidHeaderValue", "The value for one of the HTTP headers is not in the correct format.");
        }

        if (PutError is { } error)
        {
            return Error(error.Status, error.Code, $"The put is refused with {error.Code}.");
        }

        if (request.Header("If-None-Match") == "*" && blobs.ContainsKey(Key(container, name)))
        {
            return Error(409, "BlobAlreadyExists", "The specified blob already exists.");
        }

        var blob = Store(container, name, request.Body, request.Header("x-ms-blob-content-type"), null);
        return new FakeResponse(201, "Created")
            .WithHeader("ETag", blob.ETag)
            .WithHeader("Last-Modified", Http(blob.LastModified))
            .WithHeader("x-ms-request-server-encrypted", "true")
            .WithHeader("Content-Length", "0");
    }

    private FakeResponse Get(string container, string name, RecordedRequest request)
    {
        if (!blobs.TryGetValue(Key(container, name), out var blob))
        {
            return Error(404, "BlobNotFound", "The specified blob does not exist.");
        }

        var content = blob.Content;
        FakeResponse response;
        if ((request.Header("x-ms-range") ?? request.Header("Range")) is { } range && range.StartsWith("bytes=", StringComparison.Ordinal))
        {
            var bounds = range["bytes=".Length..].Split('-');
            var start = long.Parse(bounds[0], CultureInfo.InvariantCulture);
            var end = bounds.Length > 1 && bounds[1].Length > 0 ? Math.Min(long.Parse(bounds[1], CultureInfo.InvariantCulture), content.Length - 1) : content.Length - 1;
            response = new FakeResponse(206, "Partial Content").WithHeader("Content-Range", $"bytes {start}-{end}/{content.Length}");
            content = content[(int)start..(int)(end + 1)];
        }
        else
        {
            response = new FakeResponse(200, "OK");
        }

        response.ContentStream = new MemoryStream(content);
        return response
            .WithHeader("Content-Length", content.Length.ToString(CultureInfo.InvariantCulture))
            .WithHeader("Content-Type", blob.ContentType ?? "application/octet-stream")
            .WithHeader("ETag", blob.ETag)
            .WithHeader("Last-Modified", Http(blob.LastModified))
            .WithHeader("x-ms-creation-time", Http(blob.LastModified))
            .WithHeader("x-ms-blob-type", "BlockBlob")
            .WithHeader("x-ms-lease-state", "available")
            .WithHeader("x-ms-lease-status", "unlocked")
            .WithHeader("x-ms-server-encrypted", "true")
            .WithHeader("Accept-Ranges", "bytes");
    }

    private FakeResponse List(string container, IReadOnlyDictionary<string, string> query)
    {
        var prefix = query.GetValueOrDefault("prefix") ?? string.Empty;
        var marker = query.GetValueOrDefault("marker") ?? string.Empty;
        var size = query.TryGetValue("maxresults", out var maxResults) ? int.Parse(maxResults, CultureInfo.InvariantCulture) : PageSize;
        var withMetadata = (query.GetValueOrDefault("include") ?? string.Empty).Split(',').Contains("metadata", StringComparer.OrdinalIgnoreCase);

        var matching = blobs
            .Where(blob => blob.Key.StartsWith($"{container}/", StringComparison.Ordinal))
            .Select(blob => (Name: blob.Key[(container.Length + 1)..], Blob: blob.Value))
            .Where(blob => blob.Name.StartsWith(prefix, StringComparison.Ordinal) && string.CompareOrdinal(blob.Name, marker) >= 0)
            .ToList();
        var page = matching.Take(size).ToList();
        var next = matching.Count > size ? matching[size].Name : string.Empty;

        var items = page.Select(blob => new XElement(
            "Blob",
            new XElement("Name", blob.Name),
            new XElement(
                "Properties",
                new XElement("Creation-Time", Http(blob.Blob.LastModified)),
                new XElement("Last-Modified", Http(blob.Blob.LastModified)),
                new XElement("Etag", blob.Blob.ETag),
                new XElement("Content-Length", blob.Blob.Content.Length),
                new XElement("Content-Type", blob.Blob.ContentType ?? "application/octet-stream"),
                new XElement("BlobType", "BlockBlob"),
                new XElement("AccessTier", "Hot"),
                new XElement("AccessTierInferred", "true"),
                new XElement("LeaseStatus", "unlocked"),
                new XElement("LeaseState", "available"),
                new XElement("ServerEncrypted", "true")),
            withMetadata ? new XElement("Metadata", blob.Blob.Metadata.Select(entry => new XElement(entry.Key, entry.Value))) : null));

        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(
                "EnumerationResults",
                new XAttribute("ServiceEndpoint", $"{Endpoint}/"),
                new XAttribute("ContainerName", container),
                prefix.Length > 0 ? new XElement("Prefix", prefix) : null,
                marker.Length > 0 ? new XElement("Marker", marker) : null,
                query.ContainsKey("maxresults") ? new XElement("MaxResults", size) : null,
                new XElement("Blobs", items),
                new XElement("NextMarker", next)));
        return Xml(new FakeResponse(200, "OK"), document);
    }

    private FakeBlob Store(string container, string name, byte[] content, string? contentType, IReadOnlyDictionary<string, string>? metadata)
    {
        version++;
        var blob = new FakeBlob(content, contentType, Now.AddMinutes(version), $"\"0x8DE{version:X8}\"", metadata ?? new Dictionary<string, string>());
        blobs[Key(container, name)] = blob;
        return blob;
    }
}
