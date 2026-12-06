using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.ChangeEvents;

// A message of the delivery queue (spec 424-49, section 8.4): references only, never an event. Through is the head of the
// view's log the sender saw, so the delivery reads up to it. Attempt is 0 for a signal and the number of the failed
// attempts for the retry of a page, which must match the cursor's or it is stale. From is the first sequence the signal
// names, where the first delivery of a cursor that does not exist yet starts, so a new webhook gets the events after it
// was created instead of the whole history. Behind counts the re-sends of a delivery that met a replica behind the head,
// and Recovered marks a message the poison function sent once more.
public sealed record class ChangeEventDeliveryMessage
{
    // How many times a delivery that sees fewer events than Through waits for the replica to catch up (BehindDelay
    // apart) before it leaves them to a later signal.
    public const int MaxBehind = 12;

    // How long a message waits before the delivery tries a replica behind the head again, or another worker's cursor.
    public static readonly TimeSpan BehindDelay = TimeSpan.FromSeconds(5);

    // How long a poisoned message waits before it is tried once more: the platform's outage (Cosmos DB, the vault, the
    // queue) must be over by then.
    public static readonly TimeSpan RecoveryDelay = TimeSpan.FromHours(1);

    // The waits after the failed attempts of a page: 30 s, 2 min, 10 min, 30 min, 1 h, 3 h, 6 h, 12 h, about 23 hours
    // with the ninth attempt (ChangeEventWebhookOptions.MaxAllowedAttempts).
    public static readonly IReadOnlyList<TimeSpan> RetryDelays =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(3),
        TimeSpan.FromHours(6),
        TimeSpan.FromHours(12),
    ];

    private static readonly JsonSerializerSettings Settings = new()
    {
        DateParseHandling = DateParseHandling.None,
        NullValueHandling = NullValueHandling.Ignore,
    };

    public required string Organization { get; init; }

    public required string Project { get; init; }

    public required string View { get; init; }

    public required ChangeEventSink Sink { get; init; }

    // Only for ChangeEventSink.Webhook.
    public string? WebhookId { get; init; }

    public required long Through { get; init; }

    public long From { get; init; }

    public int Attempt { get; init; }

    public int Behind { get; init; }

    public bool Recovered { get; init; }

    // The signal of a webhook for the events from..through of a view.
    public static ChangeEventDeliveryMessage ForWebhook(string organization, string project, string view, string webhookId, long from, long through)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);
        return Create(organization, project, view, ChangeEventSink.Webhook, webhookId, from, through);
    }

    // The signal of Event Grid for the events from..through of a view.
    public static ChangeEventDeliveryMessage ForEventGrid(string organization, string project, string view, long from, long through)
    {
        return Create(organization, project, view, ChangeEventSink.EventGrid, null, from, through);
    }

    // The wait before the retry that follows the given number of failed attempts (at least 1).
    public static TimeSpan GetRetryDelay(int failedAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempts, 1);
        return RetryDelays[Math.Min(failedAttempts, RetryDelays.Count) - 1];
    }

    // False for a message that is not JSON, misses a field, names a webhook id that is not one (or one for Event Grid), or
    // carries negative or impossible numbers.
    public static bool TryParse(string? json, [NotNullWhen(true)] out ChangeEventDeliveryMessage? message)
    {
        message = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            message = JsonConvert.DeserializeObject<ChangeEventDeliveryMessage>(json, Settings);
        }
        catch (JsonException)
        {
            return false;
        }

        if (message is null
            || string.IsNullOrWhiteSpace(message.Organization)
            || string.IsNullOrWhiteSpace(message.Project)
            || string.IsNullOrWhiteSpace(message.View)
            || !Enum.IsDefined(message.Sink)
            || (message.Sink == ChangeEventSink.Webhook) != (message.WebhookId is not null)
            || (message.WebhookId is not null && !WebhookService.IsValidId(message.WebhookId))
            || message.Through < 1
            || message.From < 0
            || message.From > message.Through
            || message.Attempt is < 0 or > ChangeEventWebhookOptions.MaxAllowedAttempts
            || message.Behind is < 0 or > MaxBehind)
        {
            message = null;
            return false;
        }

        return true;
    }

    public string ToJson() => JsonConvert.SerializeObject(this, Settings);

    public override string ToString()
    {
        var sink = Sink == ChangeEventSink.Webhook ? $"webhook {WebhookId}" : Sink.ToString();
        return $"{Organization}/{Project}/{View} {sink} through {Through}, attempt {Attempt}";
    }

    private static ChangeEventDeliveryMessage Create(string organization, string project, string view, ChangeEventSink sink, string? webhookId, long from, long through)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        ArgumentOutOfRangeException.ThrowIfLessThan(through, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(from, through);

        return new ChangeEventDeliveryMessage
        {
            Organization = organization,
            Project = project,
            View = view,
            Sink = sink,
            WebhookId = webhookId,
            From = from,
            Through = through,
        };
    }
}
