using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.ChangeEvents;

// The queue message of parked records: references only, the records of one partition (organization and partition key)
// in their order. The replay reads them back by these ids. Attempt counts the replays that failed before this message
// (0 for the trigger's parking), and ParkedAt is when the trigger first parked them: every record is older, so all of
// them are gone RecordRetentionHours after it.
public sealed record class ChangeRecordParkedMessage(
    string Organization,
    string PartitionKey,
    IReadOnlyList<string> RecordIds,
    int Attempt = 0,
    DateTimeOffset? ParkedAt = null)
{
    // About 40 bytes an id: far below the 64 KB of a queue message, also as Base64.
    public const int MaxRecordIds = 500;

    // How long a message waits before its replay: the first try 30 seconds after the trigger parked it, then later each
    // time, and every 6 hours after the last of these until the records expire. A replay meets the outage that made the
    // trigger park the records (throttling, the gateway, a deployment), so it must outlast minutes, not seconds.
    public static readonly IReadOnlyList<TimeSpan> ReplayDelays =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(3),
        TimeSpan.FromHours(6),
    ];

    private static readonly JsonSerializerSettings Settings = new() { DateParseHandling = DateParseHandling.DateTimeOffset };

    public string ToJson() => JsonConvert.SerializeObject(this, Settings);

    // The wait before the replay of a message of this attempt.
    public static TimeSpan GetReplayDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        return ReplayDelays[Math.Min(attempt, ReplayDelays.Count - 1)];
    }

    // The messages of the ids, at most MaxRecordIds each, in their order.
    public static IReadOnlyList<ChangeRecordParkedMessage> Create(
        string organization,
        string partitionKey,
        IReadOnlyList<string> recordIds,
        DateTimeOffset? parkedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentNullException.ThrowIfNull(recordIds);

        return recordIds
            .Chunk(MaxRecordIds)
            .Select(chunk => new ChangeRecordParkedMessage(organization, partitionKey, chunk, ParkedAt: parkedAt))
            .ToList();
    }

    // False for a message that is not JSON, misses a field, names an id that is not a change record's, or counts its
    // attempts below zero.
    public static bool TryParse(string? json, [NotNullWhen(true)] out ChangeRecordParkedMessage? message)
    {
        message = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            message = JsonConvert.DeserializeObject<ChangeRecordParkedMessage>(json, Settings);
        }
        catch (JsonException)
        {
            return false;
        }

        if (message is null
            || string.IsNullOrWhiteSpace(message.Organization)
            || string.IsNullOrWhiteSpace(message.PartitionKey)
            || message.Attempt < 0
            || message.RecordIds is not { Count: > 0 and <= MaxRecordIds }
            || message.RecordIds.Any(id => id is null || !id.StartsWith(ChangeRecordIds.Prefix, StringComparison.Ordinal) || id.Length == ChangeRecordIds.Prefix.Length))
        {
            message = null;
            return false;
        }

        return true;
    }
}
