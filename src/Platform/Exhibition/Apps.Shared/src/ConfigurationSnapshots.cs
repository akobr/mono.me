using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// The resolved configurations of the tenants, each read from the platform at most once per interval, whatever the
// number of callers: one read in flight per key, and the others wait for it. A read that fails keeps the last good
// snapshot, marked stale, until a later read works. Only a key of the directory is ever read (and the keys that the
// application reads for a tenant, as the JobInstance of cad), so a caller never chooses what the platform is asked for.
internal sealed class ConfigurationSnapshots
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly StagePlatform _platform;
    private readonly TenantDirectory _directory;
    private readonly StageWatch _stage;
    private readonly ExhibitionRefreshOptions _refresh;
    private readonly TimeProvider _time;
    private readonly ILogger<ConfigurationSnapshots> _logger;

    public ConfigurationSnapshots(
        StagePlatform platform,
        TenantDirectory directory,
        StageWatch stage,
        IOptions<ExhibitionRefreshOptions> refresh,
        TimeProvider time,
        ILogger<ConfigurationSnapshots> logger)
    {
        _platform = platform;
        _directory = directory;
        _stage = stage;
        _refresh = refresh.Value;
        _time = time;
        _logger = logger;
    }

    // The configuration of a key, read again when its interval has passed. Null for a key that the directory does not
    // let the application read: no entry and no call of the platform.
    public async Task<ConfigurationRead?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (_directory.Cached?.IsReadable(key) != true)
        {
            return null;
        }

        var entry = _entries.GetOrAdd(key, static key => new Entry(key));
        Task? reading;

        lock (entry)
        {
            if (entry.Reading is null && IsDue(entry))
            {
                // On the pool: the read ends by taking this lock.
                entry.Reading = Task.Run(() => ReadAsync(entry), CancellationToken.None);
            }

            reading = entry.Reading;
        }

        if (reading is not null)
        {
            // The read belongs to every caller that waits for it: a caller's token ends its own wait only.
            await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (entry)
        {
            return new ConfigurationRead(entry.Snapshot, entry.Failure);
        }
    }

    private bool IsDue(Entry entry)
    {
        return entry.ReadAt is not { } readAt || _time.GetUtcNow() - readAt >= _refresh.At(_stage.IsLive).Configuration;
    }

    // Never throws: what it read, or how it failed, is in the entry.
    private async Task ReadAsync(Entry entry)
    {
        ConfigurationSnapshot? snapshot = null;
        PlatformFailure? failure = null;
        Exception? error = null;

        try
        {
            if (_platform.Documents is not { } documents)
            {
                throw new PlatformUnavailableException(PlatformFailure.NotSetUp);
            }

            // The library sends the tag of its last answer, so an unchanged document costs the platform's evaluation
            // but no transfer. Its ReadTimeout bounds the read; no caller's token ends it.
            var document = await documents.GetAsync(entry.Key).ConfigureAwait(false);
            snapshot = new ConfigurationSnapshot(entry.Key, document.Version, document.ETag, _time.GetUtcNow(), document.Content);
        }
        catch (Exception exception)
        {
            failure = PlatformFailure.Of(exception);
            error = exception;
        }

        PlatformFailure? previous;

        lock (entry)
        {
            previous = entry.Failure;
            entry.Snapshot = snapshot ?? entry.Snapshot;
            entry.Failure = failure;
            entry.ReadAt = _time.GetUtcNow();
            entry.Reading = null;
        }

        Report(entry.Key, previous, failure, error);
    }

    // One line when the reads of a key start to fail and one when they work again, not one per read: the log has a
    // daily cap. The exception, with the platform's own words, goes nowhere else.
    private void Report(string key, PlatformFailure? previous, PlatformFailure? failure, Exception? error)
    {
        if (failure is not null && failure.Code != previous?.Code)
        {
            if (_platform.Missing is null)
            {
                _logger.LogWarning(error, "The configuration of {Key} cannot be read ({Code}). Its last snapshot stays, marked stale, if there is one.", key, failure.Code);
            }
        }
        else if (failure is null && previous is not null)
        {
            _logger.LogInformation("The configuration of {Key} is read again.", key);
        }
    }

    // The state of one key, guarded by a lock on itself.
    private sealed class Entry
    {
        public Entry(string key)
        {
            Key = key;
        }

        public string Key { get; }

        public ConfigurationSnapshot? Snapshot { get; set; }

        // Of the latest read; null when it was good.
        public PlatformFailure? Failure { get; set; }

        // When the latest read ended, good or not.
        public DateTimeOffset? ReadAt { get; set; }

        public Task? Reading { get; set; }
    }
}
