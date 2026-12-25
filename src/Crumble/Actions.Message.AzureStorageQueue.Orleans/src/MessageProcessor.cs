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
internal sealed class MessageProcessor(
    string queueKey,
    QueueServiceClient client,
    ActionModel<MessageActionAttribute, MessageModel>[] receivers,
    IGrainFactory grains,
    IServiceProvider services,
    ILogger logger)
{
    private readonly QueueClient _queue = client.GetQueueClient(queueKey);
    private readonly QueueClient _poisonQueue = client.GetQueueClient(MessageQueues.GetPoisonQueue(queueKey));

    /// <summary>Never fails: a message that cannot be settled stays in the queue and does not touch the others.</summary>
    public async Task Process(QueueMessage message, MessagePoolingSettings settings)
    {
        try
        {
            await RunAndSettle(message, settings);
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

    private async Task RunAndSettle(QueueMessage message, MessagePoolingSettings settings)
    {
        var progress = grains.GetGrain<IMessageProgressGrain>($"{queueKey}:{message.MessageId}");

        // the delivery before was the last one, and it never ended, for example because the silo crashed
        var isTooLate = message.DequeueCount > settings.MaxDequeueCount;

        // it expires while it is hidden, or before the next poll that is sure to find it
        var isExpiring = message.ExpiresOn - message.NextVisibleOn <= settings.PoolingMaxInterval;

        var canRun = !isTooLate;
        string[]? saved = null;

        // nothing is saved before the first delivery, so most messages never touch the storage
        if (message.DequeueCount > 1)
        {
            try
            {
                saved = await progress.GetCrumbsLeft();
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
            left = await Run(left, message);

            if (left.Length > 0 && !isExpiring && message.DequeueCount != settings.MaxDequeueCount)
            {
                if (left.Length != saved?.Length)
                {
                    await progress.SaveCrumbsLeft(left);
                }

                return;
            }
        }

        if (left.Length > 0)
        {
            await SendToPoisonQueue(message, left);
        }

        await Delete(message, progress);

        if (saved is not null)
        {
            await progress.Clear();
        }
    }

    /// <summary>Runs the crumbs and gives back those that did not succeed.</summary>
    private async Task<string[]> Run(string[] crumbKeys, QueueMessage message)
    {
        var succeeded = await Task.WhenAll(crumbKeys.Select(crumbKey => Run(crumbKey, message)));
        return [.. crumbKeys.Where((_, index) => !succeeded[index])];
    }

    private async Task<bool> Run(string crumbKey, QueueMessage message)
    {
        var receiver = receivers.FirstOrDefault(receiver => receiver.CrumbKey == crumbKey);

        if (receiver is null)
        {
            // it failed on another silo of a rolling deployment, or it is gone from the code
            logger.LogWarning(
                "The crumb '{CrumbKey}' has not succeeded for the message '{MessageId}' from the queue '{QueueKey}', and this silo does not have it.",
                crumbKey,
                message.MessageId,
                queueKey);
            return false;
        }

        using var activity = Telemetry.ActivitySource.StartActivity("crumble.action", ActivityKind.Producer);

        if (activity is not null)
        {
            activity.AddTag("actionType", "message");
            activity.AddTag("queueKey", queueKey);
            activity.AddTag("messageId", message.MessageId);
            activity.AddTag("crumbKey", crumbKey);
        }

        try
        {
            // the silo has no scope around a message, as a grain has one around its activation
            await using var scope = services.CreateAsyncScope();
            await receiver.Executor(scope.ServiceProvider, new MessageModel
            {
                MessageId = message.MessageId,
                MessageText = message.MessageText ?? string.Empty,
            });
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            CountRun("failure");
            logger.LogWarning(
                exception,
                "The crumb '{CrumbKey}' failed for the message '{MessageId}' from the queue '{QueueKey}' in its delivery {DequeueCount}.",
                crumbKey,
                message.MessageId,
                queueKey,
                message.DequeueCount);
            return false;
        }

        CountRun("success");
        return true;
    }

    private void CountRun(string outcome)
    {
        Telemetry.Actions.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("actionType", "message"),
            new KeyValuePair<string, object?>("queueKey", queueKey));
    }

    private async Task SendToPoisonQueue(QueueMessage message, string[] crumbsLeft)
    {
        try
        {
            await Send();
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == QueueErrorCode.QueueNotFound)
        {
            // only now: creating it needs a right that sending does not, also when the queue exists
            await _poisonQueue.CreateIfNotExistsAsync();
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
        Task Send() => _poisonQueue.SendMessageAsync(
            message.Body ?? BinaryData.Empty,
            visibilityTimeout: null,
            timeToLive: TimeSpan.FromSeconds(-1));
    }

    /// <summary>
    /// Deletes a message that needs nothing else. When that fails, it is saved that no crumb is left, so that the next
    /// delivery only deletes it.
    /// </summary>
    private async Task Delete(QueueMessage message, IMessageProgressGrain progress)
    {
        try
        {
            await _queue.DeleteMessageAsync(message.MessageId, message.PopReceipt);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == QueueErrorCode.MessageNotFound)
        {
            logger.LogWarning(
                "The message '{MessageId}' from the queue '{QueueKey}' was gone before it could be deleted. It has expired, somebody else has deleted it, or it was hidden for less time than its crumbs ran.",
                message.MessageId,
                queueKey);
        }
        catch
        {
            await progress.SaveCrumbsLeft([]);
            throw;
        }
    }
}
