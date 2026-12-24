namespace _42.Crumble;

/// <summary>
/// Limits how long crumbs wait for the journal. All crumbs of a host share one guard. When a record takes longer than
/// <see cref="Timeout"/>, or fails after half a second or more, the journal gets no other record for the time of
/// <see cref="Pause"/>. So a journal that stops answering holds only the crumbs that ask it before the first of them gives
/// up, and then one crumb after each pause. Without the pause it would hold each crumb, and the waits would add up in
/// chains, loops and queues of crumbs until their callers time out.
/// </summary>
/// <remarks>To change the limits, register a guard of your own as a singleton.</remarks>
public sealed class JournalGuard(TimeProvider? timeProvider = null)
{
    // A quick failure costs the crumb nothing, and can belong to its record alone. A slow one is how a client of a storage
    // ends that has a time limit of its own.
    private static readonly TimeSpan SlowFailure = TimeSpan.FromMilliseconds(500);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    // the timestamp of the start of the pause, or 0 while the journal answers
    private long _pausedAt;

    // 1 while the one record that tries the journal after a pause is on its way
    private int _isTried;

    /// <summary>Gets how long a crumb waits for one record.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets how long the journal gets no record after one that took too long. Then one record tries it again, while the
    /// others still do not wait.
    /// </summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Waits for <paramref name="record"/>. Throws its failure, or a <see cref="TimeoutException"/> when it takes too long
    /// or when it is not called, because the journal is in a pause.
    /// </summary>
    /// <param name="record">Gives one record to the journal.</param>
    /// <param name="onLateFailure">Gets the failure of a record that failed only after its time was up.</param>
    public async Task RecordAsync(Func<Task> record, Action<Exception> onLateFailure)
    {
        var pausedAt = Volatile.Read(ref _pausedAt);
        var isTrial = pausedAt != 0;

        if (isTrial && (_time.GetElapsedTime(pausedAt) < Pause || Interlocked.Exchange(ref _isTried, 1) == 1))
        {
            throw new TimeoutException($"The journal took too long before, so it gets no record for {Pause}.");
        }

        try
        {
            await RecordWithLimitAsync(record, onLateFailure, pausedAt);
        }
        finally
        {
            if (isTrial)
            {
                Volatile.Write(ref _isTried, 0);
            }
        }
    }

    /// <summary>Turns a failure that is thrown at once into one of the task.</summary>
    private static async Task StartAsync(Func<Task> record) => await record();

    private static async Task ReportFailureAsync(Task recording, Action<Exception> onFailure)
    {
        try
        {
            await recording.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            onFailure(exception);
        }
    }

    private async Task RecordWithLimitAsync(Func<Task> record, Action<Exception> onLateFailure, long triedPause)
    {
        var startedAt = _time.GetTimestamp();
        var recording = StartAsync(record);

        await recording
            .WaitAsync(Timeout, _time)
            .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);

        // a record that was saved while this crumb waited for its turn to go on is not a timeout
        if (!recording.IsCompleted)
        {
            Volatile.Write(ref _pausedAt, _time.GetTimestamp());
            _ = ReportFailureAsync(recording, onLateFailure);
            throw new TimeoutException($"The journal has not answered within {Timeout}. It gets no record for {Pause}.");
        }

        if (!recording.IsCompletedSuccessfully && _time.GetElapsedTime(startedAt) >= SlowFailure)
        {
            Volatile.Write(ref _pausedAt, _time.GetTimestamp());
        }
        else if (triedPause != 0)
        {
            // Only the trial ends the pause, and only the one it was let through for. A record from before the pause says
            // nothing about the ones that hang, and on a busy host there is always one that is answered.
            Interlocked.CompareExchange(ref _pausedAt, 0, triedPause);
        }

        await recording;
    }
}
