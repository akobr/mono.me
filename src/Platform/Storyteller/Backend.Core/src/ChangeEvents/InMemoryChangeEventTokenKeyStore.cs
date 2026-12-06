namespace _42.Platform.Storyteller.ChangeEvents;

// The key of the resume tokens in the memory of one process: for the tests and a host without a store. A deployment of
// several instances needs the store of the database (Backend.CosmosDb registers it), or a token of one instance is not
// read by another.
public sealed class InMemoryChangeEventTokenKeyStore : IChangeEventTokenKeyStore
{
    private readonly object _gate = new();
    private byte[]? _key;

    public Task<byte[]?> GetAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_key?.ToArray());
        }
    }

    public Task<bool> TryCreateAsync(byte[] key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_gate)
        {
            if (_key is not null)
            {
                return Task.FromResult(false);
            }

            _key = key.ToArray();
            return Task.FromResult(true);
        }
    }
}
