using System.Diagnostics;
using Azure;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Crumble;

/// <summary>
/// Runs the crumbs of one queue for a message and settles it. The message is deleted when all its crumbs succeeded, in
/// any of its deliveries. A crumb that has succeeded does not run for it again, and after the last delivery the message
/// goes to the poison queue.
/// </summary>
/// <remarks>
/// On Orleans the call of a crumb fails after the response timeout. A host without one waits as long as the crumb runs, and a
/// crumb that never ends would stop its queue for good. So there the processor ends the wait, after the visibility timeout:
/// the message is visible again by then in any case. A crumb that still waits for its turn then does not run for this delivery.
/// Otherwise the runs of old deliveries would hold up the new ones, until all messages go to the poison queue.
/// </remarks>
internal sealed class MessageProcessor(
    string queueKey,
    QueueServiceClient client,
    EventModel<MessageEventAttribute, MessageModel>[] receivers,
    IMessageProgress progress,
    IServiceProvider services,
    TimeSpan? responseTimeout,
    TimeProvider time,
    ILogger logger)
{
    private readonly QueueClient _queue = client.GetQueueClient(queueKey);
    private readonly QueueClient _poisonQueue = client.GetQueueClient(MessageQueues.GetPoisonQueue(queueKey));

    /// <summary>Never fails: a message that cannot be settled stays in the queue and does not touch the others.</summary>
    public async Task Process(QueueMessage message, MessagePoolingSettings settings, CancellationToken stop)
    {
        try
        {
            await RunAndSettle(message, settings, stop);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "The message '{MessageId}' from the queue '{QueueKey}' could not be settled in its delivery {DequeueCount}. It comes again.",
                message.MessageId,
                queueKey,
                message.DequeueCount);
        }
    }

    private async Task RunAndSettle(QueueMessage message, MessagePoolingSettings settings, CancellationToken stop)
    {
        var received = time.GetTimestamp();
        var progressKey = $"{queueKey}:{message.MessageId}";

        // the delivery before was the last one, and it never ended, for example because its host crashed
        var isTooLate = message.DequeueCount > settings.MaxDequeueCount;

        // it expires while it is hidden, or can expire before the next poll: a pause, and a crumb that holds up the poll
        var longestRun = responseTimeout ?? settings.VisibilityTimeout;
        var isExpiring = message.ExpiresOn - message.NextVisibleOn <= settings.PoolingMaxInterval + longestRun;

        var canRun = !isTooLate;
        string[]? saved = null;

        // nothing is saved before the first delivery, so most messages never touch the storage
        var canHaveRecord = message.DequeueCount > 1;

        if (canHaveRecord)
        {
            try
            {
                saved = await stop.Limit(time, cut => progress.GetCrumbsLeft(progressKey).WaitAsync(cut));
                canHaveRecord = saved is not null;
            }
            catch (Exception exception) when (isTooLate || isExpiring)
            {
                // it goes to the poison queue without them, or it would expire and nobody would have it
                canRun = false;
                logger.LogError(
                    exception,
                    "It cannot be read which crumbs are left for the message '{MessageId}' from the queue '{QueueKey}'.",
                    message.MessageId,
                    queueKey);
            }
        }

        var left = saved ?? [.. receivers.Select(static receiver => receiver.CrumbKey)];

        if (left.Length > 0 && canRun)
        {
            left = await Run(left, message, settings.VisibilityTimeout);

            if (left.Length > 0 && !isExpiring && message.DequeueCount != settings.MaxDequeueCount)
            {
                if (left.Length != saved?.Length)
                {
                    await stop.Limit(time, progress.SaveCrumbsLeft(progressKey, left));
                }

                return;
            }
        }

        if (left.Length > 0)
        {
            try
            {
                await SendToPoisonQueue(message, left, stop);
            }
            catch when (canRun && left.Length != saved?.Length)
            {
                // it can come again, and must not run the crumbs that have succeeded now
                await stop.Limit(time, progress.SaveCrumbsLeft(progressKey, left));
                throw;
            }
        }

        // until then nobody else can have received it
        var isHidden = () => time.GetElapsedTime(received) < settings.VisibilityTimeout;
        var isGone = await Delete(message, progressKey, isHidden, stop);

        if (isGone && canHaveRecord)
        {
            await Clear(message, progressKey, stop);
        }
    }

    /// <summary>Runs the crumbs and gives back those that did not succeed.</summary>
    private async Task<string[]> Run(string[] crumbKeys, QueueMessage message, TimeSpan visibilityTimeout)
    {
        var succeeded = await Task.WhenAll(crumbKeys.Select(crumbKey => Run(crumbKey, message, visibilityTimeout)));
        return [.. crumbKeys.Where((_, index) => !succeeded[index])];
    }

    private async Task<bool> Run(string crumbKey, QueueMessage message, TimeSpan visibilityTimeout)
    {
        var receiver = receivers.FirstOrDefault(receiver => receiver.CrumbKey == crumbKey);

        if (receiver is null)
        {
            // it failed on another host of a rolling deployment, or it is gone from the code
            logger.LogWarning(
                "The crumb '{CrumbKey}' has not succeeded for the message '{MessageId}' from the queue '{QueueKey}', and this host does not have it.",
                crumbKey,
                message.MessageId,
                queueKey);
            return false;
        }

        using var activity = Telemetry.ActivitySource.StartActivity("crumble.event", ActivityKind.Producer);

        if (activity is not null)
        {
            activity.AddTag("eventType", EventKeys.Message);
            activity.AddTag("queueKey", queueKey);
            activity.AddTag("messageId", message.MessageId);
            activity.AddTag("crumbKey", crumbKey);
        }

        try
        {
            var run = Call(receiver, message, visibilityTimeout);

            if (responseTimeout is null)
            {
                await run.WaitAsync(visibilityTimeout, time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                if (!run.IsCompleted)
                {
                    activity?.SetStatus(ActivityStatusCode.Error, "The crumb has not ended within the VisibilityTimeout.");
                    CountRun("failure");
                    logger.LogWarning(
                        "The crumb '{CrumbKey}' has not ended within {VisibilityTimeout} for the message '{MessageId}' from the queue '{QueueKey}' in its delivery {DequeueCount}. This run counts as failed, although a crumb that has begun goes on. The VisibilityTimeout must be longer than the longest crumb, with its wait for its turn.",
                        crumbKey,
                        visibilityTimeout,
                        message.MessageId,
                        queueKey,
                        message.DequeueCount);
                    _ = LogLateFailure(run, crumbKey, message);
                    return false;
                }
            }

            await run;
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            CountRun("failure");
            LogFailure(exception, crumbKey, message);
            return false;
        }

        CountRun("success");
        return true;
    }

    /// <summary>Calls a crumb with a context and a scope that last until its end, also when nobody waits for it any more.</summary>
    private async Task Call(EventModel<MessageEventAttribute, MessageModel> receiver, QueueMessage message, TimeSpan visibilityTimeout)
    {
        using var turnLimit = responseTimeout is null ? new CancellationTokenSource(visibilityTimeout, time) : null;
        var context = new CrumbExecutionContext { TurnLimit = turnLimit?.Token ?? CancellationToken.None };
        context.SetEvent(EventKeys.Message, queueKey, message.MessageId);
        using var running = RunningCrumbContext.Enter(context);

        // a host has no scope around a message
        await using var scope = services.CreateAsyncScope();
        await receiver.Executor(scope.ServiceProvider, new MessageModel
        {
            MessageId = message.MessageId,
            MessageText = message.MessageText ?? string.Empty,
        });
    }

    /// <summary>
    /// Waits for a crumb that the processor does not wait for any more. Otherwise its failure would be in no log, and would
    /// reach the application as the exception of a task that nobody has observed.
    /// </summary>
    private async Task LogLateFailure(Task run, string crumbKey, QueueMessage message)
    {
        try
        {
            await run;
        }
        catch (Exception exception)
        {
            LogFailure(exception, crumbKey, message);
        }
    }

    private void LogFailure(Exception exception, string crumbKey, QueueMessage message)
    {
        logger.LogWarning(
            exception,
            "The crumb '{CrumbKey}' failed for the message '{MessageId}' from the queue '{QueueKey}' in its delivery {DequeueCount}.",
            crumbKey,
            message.MessageId,
            queueKey,
            message.DequeueCount);
    }

    private void CountRun(string outcome)
    {
        Telemetry.Events.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("eventType", EventKeys.Message),
            new KeyValuePair<string, object?>("queueKey", queueKey));
    }

    private async Task SendToPoisonQueue(QueueMessage message, string[] crumbsLeft, CancellationToken stop)
    {
        try
        {
            await Send();
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == QueueErrorCode.QueueNotFound)
        {
            // only now: creating it needs a right that sending does not, also when the queue exists
            await stop.Limit(time, cut => _poisonQueue.CreateIfNotExistsAsync(cancellationToken: cut));
            await Send();
        }

        logger.LogError(
            "The message '{MessageId}' from the queue '{QueueKey}' is in the poison queue '{PoisonQueue}' after {DequeueCount} deliveries. Crumbs that are not known to have succeeded: {CrumbKeys}.",
            message.MessageId,
            queueKey,
            _poisonQueue.Name,
            message.DequeueCount,
            string.Join(", ", crumbsLeft));

        // the body, not the text, which is not the same for bytes; and without an end, because nothing else has the message
        Task Send() => stop.Limit(time, cut => _poisonQueue.SendMessageAsync(
            message.Body ?? BinaryData.Empty,
            visibilityTimeout: null,
            timeToLive: TimeSpan.FromSeconds(-1),
            cut));
    }

    /// <summary>
    /// Deletes a message that needs nothing else. When that fails, it is saved that no crumb is left, so that the next
    /// delivery only deletes it.
    /// </summary>
    /// <returns>Whether nobody needs any more what is saved for the message.</returns>
    private async Task<bool> Delete(QueueMessage message, string progressKey, Func<bool> isHidden, CancellationToken stop)
    {
        try
        {
            await stop.Limit(time, cut => _queue.DeleteMessageAsync(message.MessageId, message.PopReceipt, cut));
            return true;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == QueueErrorCode.MessageNotFound && isHidden())
        {
            logger.LogWarning(
                "The message '{MessageId}' from the queue '{QueueKey}' was gone before it could be deleted. It has expired, or somebody else has deleted it.",
                message.MessageId,
                queueKey);
            return true;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == QueueErrorCode.MessageNotFound || exception.ErrorCode == QueueErrorCode.PopReceiptMismatch)
        {
            // the service gives either answer for the receipt of a message that somebody else has received since then
            await stop.Limit(time, progress.SaveCrumbsLeft(progressKey, []));
            logger.LogWarning(
                "The message '{MessageId}' from the queue '{QueueKey}' was hidden for less time than its crumbs ran, so somebody else can have received it too. The VisibilityTimeout must be longer.",
                message.MessageId,
                queueKey);
            return false;
        }
        catch
        {
            await stop.Limit(time, progress.SaveCrumbsLeft(progressKey, []));
            throw;
        }
    }

    /// <summary>Clears what is saved for a message that does not come again. When that fails, the message is settled all the same.</summary>
    private async Task Clear(QueueMessage message, string progressKey, CancellationToken stop)
    {
        try
        {
            await stop.Limit(time, progress.Clear(progressKey));
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "The message '{MessageId}' from the queue '{QueueKey}' is settled, but its record could not be cleared and can stay in its storage.",
                message.MessageId,
                queueKey);
        }
    }
}
