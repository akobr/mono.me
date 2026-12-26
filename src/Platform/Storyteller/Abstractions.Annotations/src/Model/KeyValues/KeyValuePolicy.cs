using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller;

// What a project allows and uses for its key/value secrets. Stored on the project's access point.
public record class KeyValuePolicy
{
    // The lists below are arrays, not collection expressions of IReadOnlyList: Newtonsoft, which reads stored policies too,
    // sets the stored list in place of an array, but adds to any other list it gets from the property, and the stored values
    // are then lost. Its JsonProperty attribute (ObjectCreationHandling) would make the members nullable in the OpenAPI document.
    private readonly SecretDeliveryKind[]? _secretDeliveryKinds;
    private readonly bool _requireMtls;

    public IReadOnlyList<KeyValueProtection> AllowedProtections { get; init; } = new[] { KeyValueProtection.Public, KeyValueProtection.Standard };

    public KeyValueProtection DefaultSecretProtection { get; init; } = KeyValueProtection.Standard;

    // The only machines that get secret values and write them, distinct and in enum order; empty: every machine with the
    // scope. A policy stored before this member existed has only RequireMtlsForSecretDelivery, whose true meant machines
    // with a certificate.
    public IReadOnlyList<SecretDeliveryKind> SecretDeliveryKinds
    {
        get => _secretDeliveryKinds ?? (_requireMtls ? [SecretDeliveryKind.Certificate] : []);
        init => _secretDeliveryKinds = value is null ? null : [.. value.Distinct().Order()];
    }

    // Read-only and never stored: per machine choice above whether it can be made now, and why not. Null outside an
    // answer of the policy.
    public IReadOnlyList<SecretDeliveryOption>? SecretDeliveryOptions { get; init; }

    // True while SecretDeliveryKinds is not empty, for older clients and for an older API that reads the stored policy. An
    // older API then delivers to machines with a certificate, whatever is chosen: for Federated alone these are other
    // machines, not fewer. Any write of the access point by an older API (a member, the settings) drops SecretDeliveryKinds,
    // and the choice then reads as Certificate. A given value counts only without SecretDeliveryKinds, in whichever order
    // the two are read.
    public bool RequireMtlsForSecretDelivery
    {
        get => SecretDeliveryKinds.Count > 0;
        init => _requireMtls = value;
    }

    // Read-only, set by the platform: recorded by the project's first Standard write, an Administrator allowing the level,
    // a rotation, or the daily check.
    public ProtectionKeyInfo? Standard { get; init; }

    public HsmSettings? Hsm { get; init; }

    public ByokSettings? Byok { get; init; }

    public IReadOnlyList<ClientEncryptionRecipient> Recipients { get; init; } = [];

    // Read-only, the re-wrap in progress after a key rotation.
    public RewrapStatus? Rewrap { get; init; }

    public ulong Version { get; init; }

    // Null for the defaults.
    public AuditStamp? Modified { get; init; }
}

public record class ProtectionKeyInfo
{
    // The versionless key-encryption key id.
    public required string KeyId { get; init; }

    public required string CurrentKeyVersion { get; init; }

    public DateTimeOffset? NextRotationAt { get; init; }

    public DateTimeOffset? CheckedAt { get; init; }
}

[JsonConverter(typeof(StringEnumConverter))]
public enum HsmBackend
{
    KeyVaultPremium = 0,
    ManagedHsm,
}

public record class HsmSettings
{
    // Read-only: a shared Premium vault, or the organization's own Managed HSM.
    public HsmBackend Backend { get; init; }

    public ProtectionKeyInfo? Key { get; init; }

    public TimeSpan RotationInterval { get; init; } = TimeSpan.FromDays(365);
}

[JsonConverter(typeof(StringEnumConverter))]
public enum CustomerKeyHealth
{
    Unknown = 0,
    Healthy,
    Unavailable,
}

// The customer's own key-encryption key, in the customer's vault and tenant.
public record class ByokSettings
{
    // Versionless key id, e.g. https://customer.vault.azure.net/keys/storyteller-kek
    public required string KeyUri { get; init; }

    public required string TenantId { get; init; }

    public DateTimeOffset? VerifiedAt { get; init; }

    public string? CurrentKeyVersion { get; init; }

    public CustomerKeyHealth Health { get; init; }

    public DateTimeOffset? LastCheckedAt { get; init; }

    public string? LastError { get; init; }
}

// An RSA public key as a JWK (RFC 7517), the form clients encrypt for.
public record class RsaJsonWebKey
{
    public string Kty { get; init; } = "RSA";

    public required string N { get; init; }

    public required string E { get; init; }
}

// Who can read client-encrypted (Hyok) values: an application of the customer with its own key pair.
public record class ClientEncryptionRecipient
{
    // The JWE kid, [A-Za-z0-9_-]{1,64}.
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required RsaJsonWebKey PublicKey { get; init; }

    public bool IsEnabled { get; init; } = true;

    public required AuditStamp Created { get; init; }
}

public record class RewrapStatus
{
    public required KeyValueProtection Protection { get; init; }

    public required string TargetKeyVersion { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public long Processed { get; init; }

    public long Remaining { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public string? LastError { get; init; }
}
