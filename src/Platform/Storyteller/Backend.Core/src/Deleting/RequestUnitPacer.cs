namespace _42.Platform.Storyteller.Deleting;

// Keeps a purge within its budget of request units: after every query page and batch the purge reports the request
// charge, and the pacer waits as long as that charge takes at the budget (charge / MaxRequestUnitsPerSecond seconds) on
// the injected clock. The time the operation itself took is not subtracted, so the purge never spends more than the
// budget; the free tier's 1000 RU/s stays usable for every other request of the deployment. One pacer serves one run.
public sealed class RequestUnitPacer
{
    private readonly double _maxRequestUnitsPerSecond;
    private readonly TimeProvider _timeProvider;

    public RequestUnitPacer(int maxRequestUnitsPerSecond, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRequestUnitsPerSecond, 1);
        _maxRequestUnitsPerSecond = maxRequestUnitsPerSecond;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // Every charge reported so far, for the report of the purge.
    public double TotalCharge { get; private set; }

    // How long the pacer has waited so far.
    public TimeSpan TotalWait { get; private set; }

    // How long a charge takes at the budget; a charge that is not positive (or not a number) takes nothing.
    public TimeSpan DelayOf(double requestCharge)
    {
        return double.IsFinite(requestCharge) && requestCharge > 0
            ? TimeSpan.FromSeconds(requestCharge / _maxRequestUnitsPerSecond)
            : TimeSpan.Zero;
    }

    // Records the charge of an operation that has run and waits as long as it takes at the budget.
    public async Task SpendAsync(double requestCharge, CancellationToken cancellationToken = default)
    {
        var delay = DelayOf(requestCharge);

        if (delay <= TimeSpan.Zero)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return;
        }

        TotalCharge += requestCharge;
        TotalWait += delay;
        await Task.Delay(delay, _timeProvider, cancellationToken);
    }
}
