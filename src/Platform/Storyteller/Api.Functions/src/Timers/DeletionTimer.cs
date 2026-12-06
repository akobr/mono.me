using _42.Platform.Storyteller.Deleting;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Timers;

// Every minute: the purge of deleted organizations, projects and views whose restore window closed or whose purge was
// asked for. A timer runs as one instance per deployment, so one purge runs at a time and Deletion:MaxRequestUnitsPerSecond
// is the deployment's budget; a run works for at most its slice (DeletionTiming.Slice) and leaves the rest to the next.
public class DeletionTimer
{
    private readonly IDeletionWorker _worker;
    private readonly ILogger<DeletionTimer> _logger;

    public DeletionTimer(IDeletionWorker worker, ILogger<DeletionTimer> logger)
    {
        _worker = worker;
        _logger = logger;
    }

    [Function(nameof(DeletionTimer))]
    public async Task Run([TimerTrigger("0 * * * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        if (timer?.IsPastDue == true)
        {
            _logger.LogInformation("The purge run starts late.");
        }

        await _worker.RunAsync(DeletionTiming.Slice, cancellationToken);
    }
}
