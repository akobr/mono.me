using System;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Accessing;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.Access;

// A client app waits for its person to let it write in a project (IWriteConsentService). Stored next to the invitations,
// in the main partition of the core container. One document per party, so an app that asks again and again adds none.
public record class WriteConsentRequestEntity
{
    public const string IdPrefix = "wcr.";

    public string PartitionKey => AccessPointEntity.Partition;

    // wcr.{hash of the party} (WriteConsentEntity.HashOf).
    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string AccountId { get; init; }

    public required string ActorId { get; init; }

    public required string ClientId { get; init; }

    public required string AccessPointKey { get; init; }

    // Readable on purpose: only a direct call of the same account can use it, and asking again answers the same one.
    public required string Code { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    // Only cleans up; ExpiresAt decides.
    [JsonProperty("ttl")]
    [JsonPropertyName("ttl")]
    public required int TimeToLiveInSeconds { get; init; }

    public static WriteConsentRequestEntity Create(WriteConsentParty party, string code, DateTimeOffset expiresAt, DateTimeOffset now) => new()
    {
        Id = IdOf(party),
        AccountId = party.AccountId,
        ActorId = party.ActorId,
        ClientId = party.ClientId,
        AccessPointKey = party.AccessPointKey,
        Code = code,
        ExpiresAt = expiresAt,
        TimeToLiveInSeconds = WriteConsentEntity.TimeToLiveOf(expiresAt, now),
    };

    public static string IdOf(WriteConsentParty party) => $"{IdPrefix}{WriteConsentEntity.HashOf(party)}";

    public WriteConsentParty ToParty() => WriteConsentEntity.PartyOf(AccountId, ActorId, ClientId, AccessPointKey);

    public WriteConsentRequest ToRequest() => new() { Code = Code, Party = ToParty(), ExpiresAt = ExpiresAt };
}
