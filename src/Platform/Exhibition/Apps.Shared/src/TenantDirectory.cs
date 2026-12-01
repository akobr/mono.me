using System.Text.Json;

using _42.Platform.Storyteller.Sdk.Hosting;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared;

// The tenants of the application: the AppUsages of its Solution, active or not, with the Solution itself. Read from
// the platform's catalog at most once per interval for all callers together: one read in flight, and the others wait
// for it. A read that fails keeps the last good list, so the tenants stay known while the platform is away.
internal sealed class TenantDirectory
{
    private readonly Lock _gate = new();
    private readonly StagePlatform _platform;
    private readonly ExhibitionAppInfo _app;
    private readonly StageWatch _stage;
    private readonly ExhibitionRefreshOptions _refresh;
    private readonly TimeProvider _time;
    private readonly ILogger<TenantDirectory> _logger;

    private DirectorySnapshot? _snapshot;
    private PlatformFailure? _failure;
    private DateTimeOffset? _readAt;
    private Task? _reading;

    public TenantDirectory(
        StagePlatform platform,
        ExhibitionAppInfo app,
        StageWatch stage,
        IOptions<ExhibitionRefreshOptions> refresh,
        TimeProvider time,
        ILogger<TenantDirectory> logger)
    {
        _platform = platform;
        _app = app;
        _stage = stage;
        _refresh = refresh.Value;
        _time = time;
        _logger = logger;
    }

    // The last good read, however old; null before the first one.
    public DirectorySnapshot? Cached
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    // The directory, read again when its interval has passed. Throws PlatformUnavailableException when it cannot be
    // read and none is cached.
    public async Task<DirectorySnapshot> GetAsync(CancellationToken cancellationToken)
    {
        Task? reading;

        lock (_gate)
        {
            if (_reading is null && IsDue())
            {
                // On the pool: the read ends by taking this lock.
                _reading = Task.Run(ReadAsync, CancellationToken.None);
            }

            reading = _reading;
        }

        if (reading is not null)
        {
            // The read belongs to every caller that waits for it: a caller's token ends its own wait only.
            await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (_gate)
        {
            return _snapshot ?? throw new PlatformUnavailableException(_failure ?? PlatformFailure.Unavailable);
        }
    }

    // The tenant of a key that a caller gave, or null. A key that the cached directory does not hold is answered from
    // the cache alone, also when the cache is due: so a caller with made-up keys causes no read of the platform. A key
    // that it holds gets the directory as fresh as its interval, because the status of the tenant decides.
    public async Task<Tenant?> FindAsync(string key, CancellationToken cancellationToken)
    {
        if (Cached is { } cached && cached.Find(key) is null)
        {
            return null;
        }

        var directory = await GetAsync(cancellationToken).ConfigureAwait(false);
        return directory.Find(key);
    }

    private static Tenant ToTenant(StorytellerExecution execution)
    {
        return new Tenant
        {
            Key = execution.AnnotationKey,
            Company = execution.SubjectName,
            Application = execution.ResponsibilityName,
            Department = execution.ContextName,
            Title = execution.Title,
            Labels = execution.Labels,
            IsDisabled = execution.IsDisabled,
            ValidFrom = execution.ValidFrom,
            ExpiresAt = execution.ExpiresAt,
        };
    }

    // The values of an annotation are strings, numbers, booleans, nulls and JSON tokens of Newtonsoft.
    private static JsonElement ToJson(IReadOnlyDictionary<string, object?> values)
    {
        var json = new JObject();

        foreach (var (name, value) in values)
        {
            json[name] = value is null ? JValue.CreateNull() : JToken.FromObject(value);
        }

        using var document = JsonDocument.Parse(json.ToString(Newtonsoft.Json.Formatting.None));
        return document.RootElement.Clone();
    }

    private bool IsDue()
    {
        return _readAt is not { } readAt || _time.GetUtcNow() - readAt >= _refresh.At(_stage.IsLive).Tenants;
    }

    // Never throws: what it read, or how it failed, is in the fields.
    private async Task ReadAsync()
    {
        DirectorySnapshot? snapshot = null;
        PlatformFailure? failure = null;
        Exception? error = null;

        try
        {
            snapshot = await ReadSnapshotAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = PlatformFailure.Of(exception);
            error = exception;
        }

        PlatformFailure? previous;

        lock (_gate)
        {
            previous = _failure;
            _snapshot = snapshot ?? _snapshot;
            _failure = failure;
            _readAt = _time.GetUtcNow();
            _reading = null;
        }

        Report(previous, failure, error);
    }

    private async Task<DirectorySnapshot> ReadSnapshotAsync()
    {
        if (_platform.Catalog is not { } catalog)
        {
            throw new PlatformUnavailableException(PlatformFailure.NotSetUp);
        }

        // Inactive ones too: the application shows a tenant that is disabled, scheduled or expired, and refuses to
        // work for it. The list reads the Solution itself, but does not hand it out.
        var tenants = catalog.ListAsync(StorytellerTarget.ExecutionsOf(_app.SolutionKey).IncludingInactive());
        var solution = catalog.GetAsync(_app.SolutionKey);

        try
        {
            await Task.WhenAll(tenants, solution).ConfigureAwait(false);
        }
        catch
        {
            // Both ended, so neither failure is left unobserved; the first one is the answer.
            _ = tenants.Exception;
            _ = solution.Exception;
            throw;
        }

        if (await solution.ConfigureAwait(false) is not { } annotation)
        {
            throw new PlatformUnavailableException(PlatformFailure.NotFound);
        }

        return new DirectorySnapshot(
            new SolutionInfo(_app.SolutionKey, annotation.Title, annotation.Description, ToJson(annotation.Values)),
            (await tenants.ConfigureAwait(false)).Select(ToTenant).ToList().AsReadOnly(),
            _time.GetUtcNow(),
            _app.ExtraKeys);
    }

    // One line when the reads start to fail and one when they work again, not one per read: the log has a daily cap.
    // previous: how the read before this one failed. A platform that is not set up was said at the start.
    private void Report(PlatformFailure? previous, PlatformFailure? failure, Exception? error)
    {
        if (failure is not null && failure.Code != previous?.Code)
        {
            if (_platform.Missing is null)
            {
                _logger.LogWarning(error, "The tenants of {Solution} cannot be read ({Code}). The last list stays, if there is one.", _app.SolutionKey, failure.Code);
            }
        }
        else if (failure is null && previous is not null)
        {
            _logger.LogInformation("The tenants of {Solution} are read again.", _app.SolutionKey);
        }
    }
}
