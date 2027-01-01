using Azure;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Polls one queue on one host.</summary>
internal sealed class MessageQueuePolling(
    string queueKey,
    QueueServiceClient client,
    MessageProcessor processor,
    ICrumbHostState? hostState,
    IOptionsMonitor<MessagePoolingSettings> monitor,
    TimeProvider time,
    ILogger logger)
{
    // the pause while the host takes no calls. PoolingMinInterval can be so short that it is none, and without a call to the
    // queue the loop would then keep a processor busy
    private static readonly TimeSpan PauseWithoutCalls = TimeSpan.FromMilliseconds(100);

    private readonly QueueClient _queue = client.GetQueueClient(queueKey);

    private MessagePoolingSettings _settings = monitor.CurrentValue;
    private TimeSpan _nextIdlePause;
    private bool _isQueueMissing;

    /// <summary>Polls until <paramref name="stop"/>, and then ends with the messages that it has.</summary>
    public async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var pause = await Poll(stop);
            await Task.Delay(pause, time, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>One poll with all its messages. It never fails, and gives back the pause before the next one.</summary>
    public async Task<TimeSpan> Poll(CancellationToken stop = default)
    {
        try
        {
            if (hostState is { TakesCalls: false })
            {
                // a message that is received now would lose a delivery without a run of its crumbs
                return PauseWithoutCalls;
            }

            ReadSettings();
            var messages = await Receive(stop);
            await Task.WhenAll(messages.Select(message => processor.Process(message, _settings, stop)));
            return GetPause(messages.Length);
        }
        catch (FormatException exception)
        {
            var pause = GetPause(numberOfMessages: 0);
            logger.LogError(
                exception,
                "A message in the queue '{QueueKey}' is not Base64, as its client expects, and all messages of this poll are lost for this delivery. Handle such a message in QueueClientOptions.MessageDecodingFailed. The next poll is in {Pause}.",
                queueKey,
                pause);
            return pause;
        }
        catch (Exception exception)
        {
            var pause = GetPause(numberOfMessages: 0);
            logger.LogError(exception, "The queue '{QueueKey}' could not be polled. The next poll is in {Pause}.", queueKey, pause);
            return pause;
        }
    }

    private void ReadSettings()
    {
        try
        {
            _settings = monitor.CurrentValue;
        }
        catch (Exception exception)
        {
            // out of its limits, or a text in the configuration that is no number
            logger.LogError(exception, "The changed settings for message events are not valid. The last valid ones stay.");
        }
    }

    private async Task<QueueMessage[]> Receive(CancellationToken stop)
    {
        try
        {
            var response = await stop.Limit(time, cut => _queue.ReceiveMessagesAsync(_settings.BatchSize, _settings.VisibilityTimeout, cut));
            _isQueueMissing = false;
            return response.Value;
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // there is no next poll that could do better
            return [];
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == QueueErrorCode.QueueNotFound)
        {
            if (!_isQueueMissing)
            {
                _isQueueMissing = true;
                logger.LogWarning("The queue '{QueueKey}' does not exist. Its polling goes on, in case somebody creates it.", queueKey);
            }

            return [];
        }
    }

    private TimeSpan GetPause(int numberOfMessages)
    {
        if (numberOfMessages > 0)
        {
            _nextIdlePause = TimeSpan.Zero;

            // a full batch: more messages are probably waiting
            return numberOfMessages < _settings.BatchSize ? _settings.PoolingMinInterval : TimeSpan.Zero;
        }

        var pause = _nextIdlePause;
        pause = pause < _settings.PoolingMinInterval ? _settings.PoolingMinInterval : pause;
        pause = pause > _settings.PoolingMaxInterval ? _settings.PoolingMaxInterval : pause;
        _nextIdlePause = pause * 2;
        return pause;
    }
}
