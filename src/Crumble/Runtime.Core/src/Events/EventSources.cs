using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;

namespace _42.Crumble;

/// <summary>
/// The sources of events in a host of one process, which stop together. A host stops its services one after the other, and a
/// source can wait for its crumbs until the time of the shutdown is over. What another one starts meanwhile would be lost.
/// </summary>
public sealed class EventSources(IHostApplicationLifetime lifetime) : IDisposable
{
    private readonly CancellationTokenSource _stopping = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
    private readonly ConcurrentQueue<Task> _work = new();

    /// <summary>
    /// The signal to take nothing more. It comes with the one of the application, with the stop of the first source, and when the
    /// services are disposed without a stop, as after a start that failed.
    /// </summary>
    public CancellationToken Stopping => _stopping.Token;

    /// <summary>Adds what a source does from its start until it has settled all that it took.</summary>
    /// <param name="work">It has to end soon after <see cref="Stopping"/>, and may still call crumbs until then.</param>
    public void Add(Task work) => _work.Enqueue(work);

    /// <summary>
    /// Gives the signal to all sources. The one of the application would do it too, but it runs the code that listens to it, and
    /// this code can take long.
    /// </summary>
    public Task BeginStopAsync() => _stopping.CancelAsync();

    /// <summary>
    /// Stops all sources and waits for their work. A host whose services stop at the same time has to do this before it refuses
    /// calls: a refused call counts as a failure of the crumb, and a message could end in the poison queue without a run.
    /// </summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var signal = BeginStopAsync();

        // without a source the host goes on at once, and nobody can call a crumb in between
        if (!_work.IsEmpty)
        {
            await Task.WhenAll([signal, .. _work]).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public void Dispose() => _stopping.Cancel();
}
