using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Sdk.Configuring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace _42.Platform.Storyteller.Api.Features;

// What this deployment offers: the app settings, narrowed by the section Availability of the API's own configuration,
// which applies within one poll and without a restart. The app settings are the hard limit.
//
// A new instance serves requests before it has read its own configuration (a deferred start). A request that needs what
// the platform could have turned off waits for that first read, for at most FirstReadTimeout after the start; then the
// app settings alone decide until the read succeeds. Everything else never waits, above all what that read itself needs.
//
// The provider takes a document back as a whole when another section of it is wrong (Clients, Exhibition). What it says
// here still counts: a mistake there must not turn a feature on again.
public sealed class PlatformAvailability : IDeploymentAvailability, IHostedService, IDisposable
{
    public static readonly TimeSpan FirstReadTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan FirstReadCheckInterval = TimeSpan.FromMilliseconds(100);

    private readonly IConfiguration _configuration;
    private readonly MachineAuthenticationOptions _machineOptions;
    private readonly KeyValueOptions _keyValueOptions;
    private readonly IReadOnlySet<MachineCredentialKind> _lockedKinds;
    private readonly MachineCredentialKind? _ownKind;
    private readonly IStorytellerConfigurationRefresherProvider _refreshers;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PlatformAvailability> _logger;
    private readonly long _started;
    private readonly IDisposable _reload;
    private readonly Lock _sync = new();

    private volatile DeploymentAvailability _current;
    private HashSet<string> _reported = new(StringComparer.Ordinal);
    private bool _isFirstReadOver;

    // ownKind: how the API reads its own configuration, null when it doesn't or when it reads without a credential.
    public PlatformAvailability(
        IConfiguration configuration,
        IOptions<MachineAuthenticationOptions> machineOptions,
        IOptions<KeyValueOptions> keyValueOptions,
        IStorytellerConfigurationRefresherProvider refreshers,
        TimeProvider timeProvider,
        ILogger<PlatformAvailability> logger,
        MachineCredentialKind? ownKind = null)
    {
        _configuration = configuration;
        _machineOptions = machineOptions.Value;
        _keyValueOptions = keyValueOptions.Value;
        _refreshers = refreshers;
        _timeProvider = timeProvider;
        _logger = logger;
        _ownKind = ownKind;
        _lockedKinds = GetLockedKinds(_machineOptions, ownKind);
        _started = timeProvider.GetTimestamp();
        _current = Read();
        _isFirstReadOver = !IsAwaitingFirstRead();
        _reload = ChangeToken.OnChange(configuration.GetReloadToken, Refresh);
    }

    public DeploymentAvailability Current => _current;

    // What the platform can't turn off, because the API could then not read the document that turns it on again: the kind
    // it reads its own configuration with, and the two kinds a deployment is built on, Federated and its default kind.
    public static IReadOnlySet<MachineCredentialKind> GetLockedKinds(MachineAuthenticationOptions options, MachineCredentialKind? ownKind)
    {
        ArgumentNullException.ThrowIfNull(options);
        var kinds = new HashSet<MachineCredentialKind> { MachineCredentialKind.Federated, options.DefaultCredentialKind };

        if (ownKind is { } own)
        {
            kinds.Add(own);
        }

        return kinds;
    }

    public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default)
    {
        return _lockedKinds.Contains(kind) || !_current.IsOffered(kind)
            ? ValueTask.FromResult(_current)
            : GetSettledAsync(cancellationToken);
    }

    public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default)
    {
        return !DeploymentAvailability.IsSwitchable(protection) || !_current.IsOffered(protection)
            ? ValueTask.FromResult(_current)
            : GetSettledAsync(cancellationToken);
    }

    // Hosted to exist from the start on, because it counts the time of the first read, and to say at the start what can't
    // work: app settings that turn off the machine the API reads its own configuration with.
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_ownKind is { } ownKind && _machineOptions.IsTurnedOff(ownKind))
        {
            _logger.LogWarning(
                "MachineAuth:DisabledCredentialKinds turns off {MachineKind}, the kind of the machine that the API reads its own configuration with, so no read of it can succeed.",
                ownKind);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose() => _reload.Dispose();

    private async ValueTask<DeploymentAvailability> GetSettledAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _isFirstReadOver))
        {
            return _current;
        }

        while (IsAwaitingFirstRead())
        {
            if (_timeProvider.GetElapsedTime(_started) >= FirstReadTimeout)
            {
                EndFirstRead(isRead: false);
                return _current;
            }

            await Task.Delay(FirstReadCheckInterval, _timeProvider, cancellationToken);
        }

        // The status of the source changes a moment before its values do. The reload that follows ends the wait (Refresh),
        // and a document that changes nothing has none.
        if (!Volatile.Read(ref _isFirstReadOver))
        {
            await Task.Delay(FirstReadCheckInterval, _timeProvider, cancellationToken);
        }

        EndFirstRead(isRead: true);
        return _current;
    }

    // The own configuration is on and has got no document yet, not even one that was taken back.
    private bool IsAwaitingFirstRead()
    {
        return _refreshers.Refreshers.Any(refresher => refresher.Status is { Origin: StorytellerConfigurationOrigin.Empty, IsRolledBack: false });
    }

    // The values are the ones from before the document that was taken back, which was read a moment ago, when it came.
    private bool IsRolledBack()
    {
        return _refreshers.Refreshers.Any(refresher => refresher.Status.IsRolledBack);
    }

    private void EndFirstRead(bool isRead)
    {
        lock (_sync)
        {
            if (_isFirstReadOver)
            {
                return;
            }

            Refresh();
            Volatile.Write(ref _isFirstReadOver, true);
        }

        if (!isRead)
        {
            _logger.LogError(
                "The API's own configuration has not been read {Seconds} seconds after the start, so the app settings alone decide which machine credential kinds and secret levels are offered, until a read succeeds. A feature that must never be available belongs in the app settings (MachineAuth:DisabledCredentialKinds, KeyValues:DisabledProtections).",
                (int)FirstReadTimeout.TotalSeconds);
        }
    }

    private void Refresh()
    {
        lock (_sync)
        {
            if (IsRolledBack())
            {
                return;
            }

            var previous = _current;
            var next = Read();
            _current = next;

            if (!IsAwaitingFirstRead())
            {
                Volatile.Write(ref _isFirstReadOver, true);
            }

            if (!Describe(previous).Equals(Describe(next), StringComparison.Ordinal))
            {
                _logger.LogInformation("The deployment has these features turned off now: {TurnedOff}.", Describe(next));
            }
        }
    }

    private DeploymentAvailability Read()
    {
        var section = AvailabilitySection.Read(_configuration, _lockedKinds);

        // Each problem once, for as long as it lasts: the document is read again at every poll that changed it.
        foreach (var problem in section.Problems.Where(problem => !_reported.Contains(problem)))
        {
            _logger.LogWarning("The section Availability of the API's own configuration: {Problem}", problem);
        }

        _reported = section.Problems.ToHashSet(StringComparer.Ordinal);

        return new DeploymentAvailability(
            _machineOptions,
            _keyValueOptions.DisabledProtections.Concat(section.SecretLevels),
            section.MachineKinds);
    }

    private static string Describe(DeploymentAvailability availability)
    {
        var names = availability.MachineAuthentication.DisabledCredentialKinds.Select(kind => kind.ToString())
            .Concat(availability.DisabledProtections.Select(protection => protection.ToString()))
            .ToList();
        return names.Count < 1 ? "none" : string.Join(", ", names);
    }
}
