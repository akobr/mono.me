using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TickerQ.Utilities.Interfaces;

namespace _42.Crumble;

/// <summary>
/// Makes the crumbs known to TickerQ before the application starts, and waits for those that run when it stops. TickerQ does not
/// wait for its jobs, so this service has to stop first, and <c>AddTickerQ()</c> comes before <c>AddCrumble()</c>.
/// </summary>
internal sealed class CrumbJobsService(
    TickerQCrumbRunner runner,
    ITickerQDispatcher dispatcher,
    EventSources sources,
    IOptions<HostOptions> hostOptions,
    ILogger<CrumbJobsService> logger) : IHostedLifecycleService
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        if (!dispatcher.IsEnabled)
        {
            throw new InvalidOperationException("The background services of TickerQ are disabled, so no crumb would ever run. Remove DisableBackgroundServices() from the options of AddTickerQ().");
        }

        CrumbFunctions.Register(runner.CrumbKeys);
        runner.Start();
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (!runner.TakesCalls)
        {
            logger.LogWarning("TickerQ has not started, as with TickerQStartMode.Manual. Until it does, crumbs cannot be called, and no event starts one");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The events settle what they have taken. TickerQ does not wait for the stop of this service when all services stop at once,
    /// but it does for this step. So no crumb may begin after it then, because TickerQ would take none of its calls.
    /// </summary>
    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        var settling = sources.StopAsync(cancellationToken);

        if (!hostOptions.Value.ServicesStopConcurrently)
        {
            // what stops between this step and StopAsync, such as the web server with its last requests, can still call crumbs
            await settling;
            return;
        }

        runner.BeginStop();
        await settling;
        await runner.StopAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (await runner.StopAsync(cancellationToken) is > 0 and var left)
        {
            logger.LogWarning("The application stops although {Count} crumbs still run or wait. They are lost. HostOptions.ShutdownTimeout gives them more time", left);
        }
    }

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
