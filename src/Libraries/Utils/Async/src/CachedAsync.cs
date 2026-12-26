using System;
using System.Threading;
using System.Threading.Tasks;

namespace _42.Utils.Async;

public class CachedAsync<T>
    where T : class
{
    private readonly Func<Task<T>> _factory;
    private readonly Func<T, TimeSpan> _getTtl;
    private readonly Action<Exception>? _onRefreshError;
    private readonly Func<DateTime> _getUtcNow;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private volatile Entry? _entry;
    private int _generation;

    public CachedAsync(Func<Task<T>> factory, TimeSpan ttl, Action<Exception>? onRefreshError = null)
        : this(factory, _ => ttl, onRefreshError)
    {
    }

    // How long a value is kept depends on the value, e.g. a short time for "there is none yet". A test gives its own clock.
    public CachedAsync(
        Func<Task<T>> factory,
        Func<T, TimeSpan> getTtl,
        Action<Exception>? onRefreshError = null,
        Func<DateTime>? getUtcNow = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _getTtl = getTtl ?? throw new ArgumentNullException(nameof(getTtl));
        _onRefreshError = onRefreshError;
        _getUtcNow = getUtcNow ?? (() => DateTime.UtcNow);
    }

    public async Task<T> GetValueAsync()
    {
        if (_entry is { } cached && IsFresh(cached))
        {
            return cached.Value;
        }

        await _semaphore.WaitAsync().ConfigureAwait(false);

        try
        {
            // Double-check after acquiring the lock.
            var previous = _entry;

            if (previous is not null && IsFresh(previous))
            {
                return previous.Value;
            }

            // Read before the load: a value whose load was running when Invalidate was called is stale at once.
            var generation = Volatile.Read(ref _generation);

            try
            {
                var newValue = await _factory().ConfigureAwait(false);
                _entry = new Entry(newValue, _getUtcNow().Add(_getTtl(newValue)), generation);
                return newValue;
            }
            catch (Exception ex) when (previous is not null)
            {
                // On refresh failure, keep the previous value, which stays stale: the next access tries again.
                _onRefreshError?.Invoke(ex);
                return previous.Value;
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    // The next access loads the value again, also when a load is running now.
    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
    }

    private bool IsFresh(Entry entry)
    {
        return entry.Generation == Volatile.Read(ref _generation) && _getUtcNow() < entry.ExpiresAtUtc;
    }

    private sealed class Entry
    {
        public Entry(T value, DateTime expiresAtUtc, int generation)
        {
            Value = value;
            ExpiresAtUtc = expiresAtUtc;
            Generation = generation;
        }

        public T Value { get; }

        public DateTime ExpiresAtUtc { get; }

        public int Generation { get; }
    }
}
