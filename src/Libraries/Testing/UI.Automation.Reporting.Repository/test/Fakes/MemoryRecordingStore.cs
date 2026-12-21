using System.Text;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;

// A recording store in memory: a put of a path it has is a conflict, and FailOn makes the put of a path fail; Puts lists
// the paths in the order they were put, Modified gives a path its time of writing, and Listing runs before each list.
internal sealed class MemoryRecordingStore : IRecordingStore
{
    private readonly Dictionary<string, (byte[] Content, string ContentType)> files = new(StringComparer.Ordinal);
    private readonly List<string> puts = [];

    public string Kind => "Memory";

    public IReadOnlyList<string> Puts => puts;

    public IEnumerable<string> Paths => files.Keys.Order(StringComparer.Ordinal);

    public string? FailOn { get; set; }

    public Func<string, Task>? Listing { get; set; }

    public Dictionary<string, DateTimeOffset> Modified { get; } = new(StringComparer.Ordinal);

    public string Text(string path)
    {
        return Encoding.UTF8.GetString(files[path].Content);
    }

    public string ContentType(string path)
    {
        return files[path].ContentType;
    }

    public void Add(string path, string content, DateTimeOffset? modified = null)
    {
        files[path] = (Encoding.UTF8.GetBytes(content), "text/plain");
        if (modified is { } time)
        {
            Modified[path] = time;
        }
    }

    public async Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        await (Listing?.Invoke(prefix) ?? Task.CompletedTask);
        return files
            .Where(file => file.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => new StoredFile(file.Key, file.Value.Content.Length, Modified.TryGetValue(file.Key, out var modified) ? modified : DateTimeOffset.UnixEpoch))
            .ToArray();
    }

    public async Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        if (path == FailOn)
        {
            throw new IOException("The store is full.");
        }

        if (files.ContainsKey(path))
        {
            throw new RecordingStoreConflictException(path);
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        files[path] = (buffer.ToArray(), contentType);
        puts.Add(path);
    }

    public Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        return files.TryGetValue(path, out var file)
            ? Task.FromResult<Stream>(new MemoryStream(file.Content))
            : throw new FileNotFoundException(path);
    }
}
