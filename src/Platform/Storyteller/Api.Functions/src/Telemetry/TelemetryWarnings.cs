using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Telemetry;

// A misspelled level or sampling switch doesn't stop the API, which then uses its default; this says so once at start.
internal sealed class TelemetryWarnings : IHostedService
{
    private readonly ILogger<TelemetryWarnings> _logger;
    private readonly IReadOnlyList<string> _settings;

    public TelemetryWarnings(ILogger<TelemetryWarnings> logger, IReadOnlyList<string> settings)
    {
        _logger = logger;
        _settings = settings;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var setting in _settings)
        {
            _logger.LogWarning("The value of {Setting} is not valid; it is ignored.", setting);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
