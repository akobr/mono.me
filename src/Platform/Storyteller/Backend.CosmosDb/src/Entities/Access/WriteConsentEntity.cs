using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.Access;

// A person lets a client app write in a project (IWriteConsentService). Stored next to the invitations, in the main
// partition of the core container, where its access audit record is written in the same batch.
public record class WriteConsentEntity
{
    public const string IdPrefix = "wcn.";

    public string PartitionKey => AccessPointEntity.Partition;

    // wcn.{hash of the party}: one consent per party, and a client id may be a URL, which no document id can hold.
    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string AccountId { get; init; }

    public required string ActorId { get; init; }

    public required string ClientId { get; init; }

    public required string AccessPointKey { get; init; }

    // Which project of this name the consent is for: a project created again after a purge has another instance and a
    // later creation. Both are null for a project created before they were recorded.
    public string? ProjectInstance { get; init; }

    public DateTimeOffset? ProjectCreatedAt { get; init; }

    public required DateTimeOffset GivenAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    // Only cleans up; ExpiresAt decides.
    [JsonProperty("ttl")]
    [JsonPropertyName("ttl")]
    public required int TimeToLiveInSeconds { get; init; }

    public static WriteConsentEntity Create(WriteConsentParty party, DeletionState project, DateTimeOffset expiresAt, DateTimeOffset now) => new()
    {
        Id = IdOf(party),
        AccountId = party.AccountId,
        ActorId = party.ActorId,
        ClientId = party.ClientId,
        AccessPointKey = party.AccessPointKey,
        ProjectInstance = project.ProjectInstance,
        ProjectCreatedAt = project.ProjectCreatedAt,
        GivenAt = now,
        ExpiresAt = expiresAt,
        TimeToLiveInSeconds = TimeToLiveOf(expiresAt, now),
    };

    public static string IdOf(WriteConsentParty party) => $"{IdPrefix}{HashOf(party)}";

    // A SHA-256 (hex) of the party, joined by line breaks, which none of its parts holds.
    public static string HashOf(WriteConsentParty party)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{party.AccountId}\n{party.ActorId}\n{party.ClientId}\n{party.AccessPointKey}"));
        return Convert.ToHexStringLower(hash);
    }

    // Cosmos DB takes no ttl of 0.
    public static int TimeToLiveOf(DateTimeOffset expiresAt, DateTimeOffset now)
    {
        return (int)Math.Max(1, Math.Ceiling((expiresAt - now).TotalSeconds));
    }

    // The key splits at its first dot, as everywhere.
    public static WriteConsentParty PartyOf(string accountId, string actorId, string clientId, string accessPointKey)
    {
        var segments = accessPointKey.Split('.', 2);
        return new WriteConsentParty(accountId, actorId, clientId, segments[0], segments.Length == 2 ? segments[1] : string.Empty);
    }

    // Whether the state is of the project the consent was given for.
    public bool IsFor(DeletionState project)
    {
        return project.ProjectExists
            && string.Equals(project.ProjectInstance, ProjectInstance, StringComparison.Ordinal)
            && project.ProjectCreatedAt == ProjectCreatedAt;
    }

    public WriteConsent ToConsent() => new()
    {
        Id = Id[IdPrefix.Length..],
        Party = PartyOf(AccountId, ActorId, ClientId, AccessPointKey),
        GivenAt = GivenAt,
        ExpiresAt = ExpiresAt,
    };
}
