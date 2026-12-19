namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A recording store in memory: a put of a path it has is a conflict; Puts lists the paths in the order they were put.
internal sealed class MemoryRecordingStore(string kind = "Memory") : IRecordingStore
{
    private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
    private readonly List<string> puts = [];

    public string Kind { get; } = kind;

    public IReadOnlyList<string> Puts => puts;

    public Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        var listed = files
            .Where(file => file.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => new StoredFile(file.Key, file.Value.Length, TestData.Start))
            .ToArray();
        return Task.FromResult<IReadOnlyList<StoredFile>>(listed);
    }

    public async Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        if (files.ContainsKey(path))
        {
            throw new RecordingStoreConflictException(path);
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        files[path] = buffer.ToArray();
        puts.Add(path);
    }

    public Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        return files.TryGetValue(path, out var content)
            ? Task.FromResult<Stream>(new MemoryStream(content))
            : throw new FileNotFoundException(path);
    }
}
