using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Entities.Access;

// That an Owner of an organization was told about a pair of versions of the agreements: written when the Owner accepts
// them at the sign-in, which is how an Owner is told today (docs/Platform/Storyteller/access.md#agreements). Stored next
// to the accounts in the main partition of the core container, created once and never changed, so the first time an
// Owner was told stays. No route reads it; support reads the documents.
public record class AgreementNoticeEntity
{
    public const string IdPrefix = "agn.";

    public string PartitionKey => "access";

    // agn.{organization}.{hash} (IdOf): the same Owner and versions give the same id, whatever the account id holds.
    [JsonProperty("id")]
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string Organization { get; init; }

    // The Owner who was told.
    public required string AccountId { get; init; }

    public required string CustomerLicenseVersion { get; init; }

    // None for a private person, who doesn't accept the Data Processing Agreement.
    public string? DataProcessingVersion { get; init; }

    // Business or Consumer (AgreementSignUps): the capacity of the acceptance the Owner was told about.
    public string? SignedUpAs { get; init; }

    public required DateTimeOffset NotifiedAt { get; init; }

    // The configured dates the versions apply from (yyyy-MM-dd), when set. Nothing computes when a change applies to
    // the organization: the notice keeps when it was told and these dates, and the CLA decides.
    public string? CustomerLicenseEffectiveFrom { get; init; }

    public string? DataProcessingEffectiveFrom { get; init; }

    // A SHA-256 (hex) of the account id and both versions, joined by line breaks, which none of them holds. A private
    // person has no DPA version and hashes an empty one, so their later switch to business writes a notice of its own.
    public static string IdOf(string organization, string accountId, string customerLicenseVersion, string? dataProcessingVersion)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{accountId}\n{customerLicenseVersion}\n{dataProcessingVersion ?? string.Empty}"));
        return $"{IdPrefix}{organization}.{Convert.ToHexStringLower(hash)}";
    }
}
