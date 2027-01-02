using System.Collections.Concurrent;
using Azure;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Moq;
using Shouldly;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

/// <summary>
/// A queue whose time stands still: a message that was received stays hidden until the test calls
/// <see cref="ShowAgain"/>. What happens to its messages is in the list that the queues of a test share.
/// </summary>
internal sealed class QueueInMemory(string name, List<string> events) : QueueClient
{
    public static readonly RequestFailedException NotFound = new(404, "missing", QueueErrorCode.QueueNotFound.ToString(), null);

    public static readonly RequestFailedException MessageNotFound = new(404, "gone", QueueErrorCode.MessageNotFound.ToString(), null);

    public static readonly RequestFailedException ReceiptMismatch = new(400, "old", QueueErrorCode.PopReceiptMismatch.ToString(), null);

    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly List<Entry> _entries = [];

    public override string Name => name;

    /// <summary>Gets the bodies of the messages that are not deleted, also of the hidden ones.</summary>
    public IEnumerable<BinaryData?> Bodies => _entries.Select(static entry => entry.Body);

    /// <summary>
    /// Gets the sizes and the visibility timeouts of the polls. A poll is here when it has taken its messages, so it gets none of
    /// those that a test puts afterwards.
    /// </summary>
    public ConcurrentQueue<(int? MaxMessages, TimeSpan? VisibilityTimeout)> Polls { get; } = [];

    /// <summary>Gets or sets what each poll does instead of an answer.</summary>
    public Exception? ReceiveFailure { get; set; }

    /// <summary>Gets or sets what the answer of a poll waits for, after its messages are hidden.</summary>
    public Task? ReceiveAnswer { get; set; }

    /// <summary>Gets or sets what the answers of all other calls wait for.</summary>
    public Task? SettleAnswer { get; set; }

    public Exception? SendFailure { get; set; }

    public Exception? DeleteFailure { get; set; }

    /// <summary>Gets or sets a value indicating whether the queue exists. Only a queue that does not is created.</summary>
    public bool IsCreated { get; set; } = true;

    /// <param name="body">The body of the message.</param>
    /// <param name="deliveries">How many times it was received before.</param>
    /// <param name="timeToLive">When it expires, or null for a message that does not.</param>
    public string Put(BinaryData? body, int deliveries = 0, TimeSpan? timeToLive = null)
    {
        var id = $"{name}-{_entries.Count + 1}";
        _entries.Add(new Entry(id, body) { Deliveries = deliveries, ExpiresOn = Now + (timeToLive ?? TimeSpan.FromDays(7)) });
        return id;
    }

    public string Put(string text, int deliveries = 0, TimeSpan? timeToLive = null) => Put(BinaryData.FromString(text), deliveries, timeToLive);

    public void ShowAgain() => _entries.ForEach(static entry => entry.IsHidden = false);

    public override async Task<Response<QueueMessage[]>> ReceiveMessagesAsync(
        int? maxMessages = null, TimeSpan? visibilityTimeout = null, CancellationToken cancellationToken = default)
    {
        var received = ReceiveFailure is null ? _entries.Where(static entry => !entry.IsHidden).Take(maxMessages ?? 1).ToArray() : [];

        foreach (var entry in received)
        {
            entry.IsHidden = true;
            entry.Deliveries++;
        }

        Polls.Enqueue((maxMessages, visibilityTimeout));

        if (ReceiveFailure is not null)
        {
            throw ReceiveFailure;
        }

        await Wait(ReceiveAnswer, cancellationToken);
        return Response.FromValue(
            received.Select(entry => QueuesModelFactory.QueueMessage(entry.Id, entry.Receipt, entry.Body, entry.Deliveries, Now + visibilityTimeout, null, entry.ExpiresOn)).ToArray(),
            Mock.Of<Response>());
    }

    public override async Task<Response> DeleteMessageAsync(string messageId, string popReceipt, CancellationToken cancellationToken = default)
    {
        await Wait(SettleAnswer, cancellationToken);

        if (DeleteFailure is not null)
        {
            throw DeleteFailure;
        }

        // the messages of one poll can end at the same moment
        lock (events)
        {
            _entries.RemoveAll(entry => entry.Id == messageId && entry.Receipt == popReceipt).ShouldBe(1);
            events.Add($"{messageId} deleted");
        }

        return Mock.Of<Response>();
    }

    public override async Task<Response> CreateIfNotExistsAsync(IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default)
    {
        await Wait(SettleAnswer, cancellationToken);
        IsCreated.ShouldBeFalse("the right to create a queue is needed only when it does not exist");
        IsCreated = true;
        events.Add($"{name} created");
        return Mock.Of<Response>();
    }

    public override async Task<Response<SendReceipt>> SendMessageAsync(
        BinaryData message, TimeSpan? visibilityTimeout = null, TimeSpan? timeToLive = null, CancellationToken cancellationToken = default)
    {
        if (SendFailure is not null)
        {
            throw SendFailure;
        }

        if (!IsCreated)
        {
            throw NotFound;
        }

        await Wait(SettleAnswer, cancellationToken);

        lock (events)
        {
            var id = Put(message);
            events.Add($"{id} sent for {timeToLive?.ToString() ?? "seven days"}");
            return Response.FromValue(QueuesModelFactory.SendReceipt(id, default, default, "receipt", default), Mock.Of<Response>());
        }
    }

    private static async Task Wait(Task? answer, CancellationToken cancellationToken)
    {
        try
        {
            await (answer ?? Task.CompletedTask).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException exception)
        {
            // the client of Azure does this when an attempt before has failed on its own
            throw new AggregateException("Retry failed after 2 tries.", exception);
        }
    }

    private sealed record Entry(string Id, BinaryData? Body)
    {
        public int Deliveries { get; set; }

        public bool IsHidden { get; set; }

        public DateTimeOffset ExpiresOn { get; init; }

        /// <summary>Gets the receipt of the last delivery. Only this one deletes the message.</summary>
        public string Receipt => $"{Id}:{Deliveries}";
    }
}
