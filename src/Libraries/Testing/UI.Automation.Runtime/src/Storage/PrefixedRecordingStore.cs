namespace _42.Testing.UI.Automation.Runtime.Storage;

// A store under Recording:Store:Prefix: each path of this store is <prefix>/<path> in the inner one, and its listings
// leave the prefix out, so a publisher lays its sets out alike with and without a prefix.
internal sealed class PrefixedRecordingStore : IRecordingStore
{
    private readonly IRecordingStore inner;

    public PrefixedRecordingStore(IRecordingStore inner, string prefix)
    {
        ArgumentNullException.ThrowIfNull(inner);
        RecordingStorePaths.CheckPath(prefix, nameof(prefix));

        this.inner = inner;
        Prefix = prefix;
    }

    public string Kind => inner.Kind;

    // '/'-separated names without a '/' around them.
    public string Prefix { get; }

    public async Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPrefix(prefix, nameof(prefix));

        var start = Prefix.Length + 1;
        var files = await inner.ListAsync($"{Prefix}{RecordingStorePaths.Separator}{prefix}", cancellationToken);
        return [.. files.Select(file => file with { Path = file.Path[start..] })];
    }

    public Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        return inner.PutAsync(Inner(path), content, contentType, cancellationToken);
    }

    public Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        return inner.OpenAsync(Inner(path), cancellationToken);
    }

    private string Inner(string path)
    {
        RecordingStorePaths.CheckPath(path, nameof(path));
        return $"{Prefix}{RecordingStorePaths.Separator}{path}";
    }
}
