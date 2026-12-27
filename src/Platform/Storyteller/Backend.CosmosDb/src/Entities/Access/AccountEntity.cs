using System.Collections.Generic;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.Access;

public record class AccountEntity
{
    public string PartitionKey => "access";

    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string UserName { get; init; }

    public required string Name { get; init; }

    public required Dictionary<string, AccountRole> AccessMap { get; init; } = new();

    // The personal organization of the account. It counts only while that organization is personal and names this account
    // (AccessPointEntity.PersonalAccountId), so a purge and a switch to commercial free it without writing here.
    public string? PersonalOrganization { get; init; }

    // The agreements the account accepted, oldest first. Not required: an account stored before they were kept has none,
    // and reads as null instead of failing every point read. Every writer of an existing account copies the entity it
    // read, so the record stays.
    public List<AgreementAcceptanceEntity>? Agreements { get; init; }
}
