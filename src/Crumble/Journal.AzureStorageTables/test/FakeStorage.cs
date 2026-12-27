using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Azure.Core.Pipeline;
using Azure.Data.Tables;
using Azure.Storage.Blobs;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

/// <summary>
/// A storage account for what Azurite never does: it fails, hangs and loses answers as a test says. The clients are the
/// real ones, with no wait between their tries.
/// </summary>
internal sealed class FakeStorage : HttpMessageHandler
{
    private const string Connection = "DefaultEndpointsProtocol=https;AccountName=journal;AccountKey=a2V5;EndpointSuffix=core.windows.net";

    public FakeStorage()
    {
        var tables = new TableClientOptions { Transport = new HttpClientTransport(this) };
        tables.Retry.Delay = TimeSpan.Zero;
        Tables = new TableServiceClient(Connection, tables);

        var blobs = new BlobClientOptions { Transport = new HttpClientTransport(this) };
        blobs.Retry.Delay = TimeSpan.Zero;
        Blobs = new BlobServiceClient(Connection, blobs);
    }

    public TableServiceClient Tables { get; }

    public BlobServiceClient Blobs { get; }

    /// <summary>What the storage does with a request before it answers with success. A result is the answer instead.</summary>
    public Func<StorageRequest, CancellationToken, Task<HttpResponseMessage?>> OnRequest { get; set; } =
        static (_, _) => Task.FromResult<HttpResponseMessage?>(null);

    public ConcurrentQueue<StorageRequest> Requests { get; } = [];

    public IEnumerable<StorageRequest> Uploads => Requests.Where(static request => request.IsUpload);

    /// <summary>The rows as they were sent.</summary>
    public IEnumerable<JsonElement> Rows => Requests.Where(static request => request.IsRow).Select(static request => JsonElement.Parse(request.Body));

    /// <summary>Gets the answer of the service that was asked: blobs answer in XML, and tables in JSON.</summary>
    public static HttpResponseMessage Failure(StorageRequest request, HttpStatusCode status, string code)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = request.IsBlobService
                ? new StringContent($"<Error><Code>{code}</Code><Message>{code}</Message></Error>", Encoding.UTF8, "application/xml")
                : JsonContent.Create(new Dictionary<string, object>
                {
                    ["odata.error"] = new { code, message = new { lang = "en-US", value = code } },
                }),
        };
        response.Headers.Add("x-ms-error-code", code);
        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var received = new StorageRequest(
            request.RequestUri!,
            request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken),
            request.Headers.Contains("If-None-Match"));
        Requests.Enqueue(received);

        var response = await OnRequest(received, cancellationToken) ?? new HttpResponseMessage(received.IsRow ? HttpStatusCode.NoContent : HttpStatusCode.Created)
        {
            Content = new StringContent("{}"),
        };
        response.Headers.ETag ??= new("\"1\"");
        response.Content.Headers.LastModified ??= DateTimeOffset.UnixEpoch;
        return response;
    }
}
