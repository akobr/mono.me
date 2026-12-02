using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Apps.Shared;

// The resolved configurations of the tenants, each read from the platform on demand and at its pace, whatever the
// number of callers: one read in flight per key, and the next one starts no sooner than nine tenths of the interval
// after that one started (ReadPace). The callers wait for the read in flight; with a snapshot of an earlier read at
// hand they wait only until the read is as old as Exhibition:Refresh:WaitBudget, then answer from that snapshot as it
// is, and the read goes on for the requests after them. So a platform that is slow or away does not hold the
// application. A read that fails keeps the last good snapshot, marked stale, until a later read works. Only a key of
// the directory is ever read (and the keys that the application reads for a tenant, as the JobInstance of cad), so a
// caller never chooses what the platform is asked for.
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

    // The configuration of a key, read again when it is due. Null for a key that the directory does not let the
    // application read: no entry and no call of the platform.
    public async Task<ConfigurationRead?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (_directory.Cached?.IsReadable(key) != true)
        {
            return null;
        }

        var entry = _entries.GetOrAdd(key, static key => new Entry(key));
        Task? reading;
        DateTimeOffset? until = null;

        lock (entry)
        {
            var now = _time.GetUtcNow();

            if (entry.Reading is null && ReadPace.IsDue(entry.StartedAt, _refresh.At(_stage.IsLive).Configuration, now))
            {
                entry.StartedAt = now;

                // On the pool: the read ends by taking this lock.
                entry.Reading = Task.Run(() => ReadAsync(entry), CancellationToken.None);
            }

            reading = entry.Reading;

            // A snapshot of an earlier read can answer, so the request waits until the read is as old as the budget
            // and not for its end: a read of a platform that is away takes the library's retries, ten seconds and
            // more.
            if (reading is not null && entry.Snapshot is not null)
            {
                until = entry.StartedAt + _refresh.WaitBudget;
            }
        }

        if (reading is not null)
        {
            await ReadPace.WaitAsync(reading, until, _time, cancellationToken).ConfigureAwait(false);
        }

        // As it is now: after a wait that the budget ended, the snapshot and the failure are still those of the reads
        // before. Only a read that failed marks a snapshot stale, never the wait.
        lock (entry)
        {
            return new ConfigurationRead(entry.Snapshot, entry.Failure);
        }
    }

    // The read in flight of a key, for a test that waits for its end.
    internal Task ReadingOf(string key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return Task.CompletedTask;
        }

        lock (entry)
        {
            return entry.Reading ?? Task.CompletedTask;
        }
    }

    // Never throws: what it read, or how it failed, is in the entry. So the task of a read never fails, also when no
    // caller waits for it any more.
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

        // When the latest read started, however it ended: the interval of the next one counts from here, so a read
        // that failed is the read of its interval too.
        public DateTimeOffset? StartedAt { get; set; }

        public Task? Reading { get; set; }
    }
}
