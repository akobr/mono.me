using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace _42.Crumble.Testing;

/// <summary>
/// A container in memory that lists as Azure does: by name, in pages, with what is there at the time of each page, and
/// with times of whole seconds from its own clock. The tests of the events on Orleans and its cluster tests link this file.
/// </summary>
internal sealed class TestVolume
{
    private readonly SortedDictionary<string, BlobItem> _blobs = new(StringComparer.Ordinal);

    /// <param name="names">The names of the container. A client gets nothing for another name.</param>
    public TestVolume(params string[] names)
    {
        var container = new Mock<BlobContainerClient>();
        container
            .Setup(static it => it.GetBlobsAsync(It.IsAny<GetBlobsOptions>(), It.IsAny<CancellationToken>()))
            .Returns((GetBlobsOptions options, CancellationToken cancellation) => new Listing(this, options, cancellation));

        Client = Mock.Of<BlobServiceClient>(client => client.GetBlobContainerClient(It.IsIn(names)) == container.Object);
    }

    public BlobServiceClient Client { get; }

    public FakeTimeProvider Clock { get; } = new();

    /// <summary>Gets the prefix and the continuation token of each page that was asked for.</summary>
    public ConcurrentQueue<(string? Prefix, string? Token)> Pages { get; } = [];

    /// <summary>Gets or sets what happens before a page is listed.</summary>
    public Func<CancellationToken, Task> OnList { get; set; } = static _ => Task.CompletedTask;

    /// <summary>Gets or sets a value indicating whether a page ends before its first blob, as Azure can do it.</summary>
    public bool HasEmptyPages { get; set; }

    /// <summary>Creates or overwrites blobs. An overwritten one keeps the time of its creation.</summary>
    public void Put(params string[] names)
    {
        foreach (var name in names)
        {
            Put(name, metadata: null);
        }
    }

    public void Put(string name, Dictionary<string, string>? metadata)
    {
        var now = GetTime();
        var createdOn = _blobs.TryGetValue(name, out var blob) ? blob.Properties.CreatedOn : now;
        _blobs[name] = BlobsModelFactory.BlobItem(name, metadata: metadata, properties: BlobsModelFactory.BlobItemProperties(true, createdOn: createdOn, lastModified: now));
    }

    /// <summary>Creates an answer with the time of the storage, which has an error when there is a code for it.</summary>
    public Response CreateResponse(string? errorCode = null)
    {
        return errorCode is null
            ? new TestResponse(GetTime(), 200, null)
            : new TestResponse(GetTime(), 404, BinaryData.FromObjectAsJson(new { error = new { code = errorCode } }).ToStream());
    }

    private DateTimeOffset GetTime()
    {
        var now = Clock.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    private Page<BlobItem> GetPage(GetBlobsOptions options, string? token, int size)
    {
        var isEmpty = HasEmptyPages && token?.StartsWith('+') != true;
        var start = token?.TrimStart('+') ?? string.Empty;
        var blobs = _blobs
            .Where(it => it.Key.StartsWith(options.Prefix ?? string.Empty, StringComparison.Ordinal) && string.CompareOrdinal(it.Key, start) >= 0)
            .Select(it => options.Traits.HasFlag(BlobTraits.Metadata) ? it.Value : BlobsModelFactory.BlobItem(it.Key, properties: it.Value.Properties))
            .ToArray();
        var response = CreateResponse();

        if (isEmpty)
        {
            return Page<BlobItem>.FromValues([], "+" + start, response);
        }

        // the last page has an empty token
        return Page<BlobItem>.FromValues(blobs[..Math.Min(size, blobs.Length)], blobs.Length > size ? blobs[size].Name : string.Empty, response);
    }

    private sealed class Listing(TestVolume volume, GetBlobsOptions options, CancellationToken cancellation) : AsyncPageable<BlobItem>
    {
        public override IAsyncEnumerable<Page<BlobItem>> AsPages(string? continuationToken = null, int? pageSizeHint = null)
        {
            return ListAsync(continuationToken, pageSizeHint ?? 5_000, cancellation);
        }

        private async IAsyncEnumerable<Page<BlobItem>> ListAsync(string? token, int size, [EnumeratorCancellation] CancellationToken cancelled)
        {
            do
            {
                volume.Pages.Enqueue((options.Prefix, token));
                await volume.OnList(cancelled);
                cancelled.ThrowIfCancellationRequested();

                var page = volume.GetPage(options, token, size);
                token = page.ContinuationToken;
                yield return page;
            }
            while (!string.IsNullOrEmpty(token));
        }
    }

    private sealed class TestResponse(DateTimeOffset date, int status, Stream? content) : Response
    {
        public override int Status => status;

        public override string ReasonPhrase => string.Empty;

        public override Stream? ContentStream { get; set; } = content;

        public override string ClientRequestId { get; set; } = string.Empty;

        public override void Dispose()
        {
            // no operation
        }

        protected override bool TryGetHeader(string name, [NotNullWhen(true)] out string? value)
        {
            value = name == HttpHeader.Names.Date ? date.ToString("R") : null;
            return value is not null;
        }

        protected override bool TryGetHeaderValues(string name, [NotNullWhen(true)] out IEnumerable<string>? values)
        {
            values = TryGetHeader(name, out var value) ? [value] : null;
            return values is not null;
        }

        protected override bool ContainsHeader(string name) => TryGetHeader(name, out _);

        protected override IEnumerable<HttpHeader> EnumerateHeaders() => [new(HttpHeader.Names.Date, date.ToString("R"))];
    }
}
