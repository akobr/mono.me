using System.Net;

namespace _42.Platform.Storyteller.KeyValues;

// Factories for the domain errors of key/value pairs. The generic bases carry the stable error codes.
public static class KeyValueErrors
{
    public static NotFoundException NotFound(string view, string key)
    {
        return new NotFoundException($"The key '{key}' does not exist in view '{view}'.", ErrorCodes.KeyValueNotFound);
    }

    public static ConflictException Busy(string view, string key, int attempts)
    {
        return new ConflictException(
            $"The key '{key}' in view '{view}' was changed concurrently {attempts} times; retry the request.",
            ErrorCodes.KeyValueBusy);
    }

    public static PreconditionFailedException VersionMismatch(string key, ulong expected, ulong actual)
    {
        return new PreconditionFailedException(
            $"The key '{key}' is at version {actual}, not {expected}. Reload and retry.",
            ErrorCodes.KeyValueVersionMismatch);
    }

    public static ConflictException PolicyVersionMismatch(ulong expected, ulong actual)
    {
        return new ConflictException(
            $"The policy is at version {actual}, not {expected}; reload and retry.",
            ErrorCodes.PolicyVersionMismatch);
    }

    public static ConflictException ProtectionNotAllowed(KeyValueProtection protection)
    {
        return new ConflictException(
            $"The protection level '{protection}' is not allowed in this project.",
            ErrorCodes.ProtectionNotAllowed);
    }

    public static FeatureNotConfiguredException ProtectionNotConfigured(KeyValueProtection protection)
    {
        return new FeatureNotConfiguredException(
            $"The protection level '{protection}' is not configured in this deployment.",
            ErrorCodes.ProtectionNotConfigured);
    }

    // The vault has a key under the name of the level's key, but not one that lives in a hardware module. The caller can't
    // do anything about it, so the answer names no key; the provider logs which one it is.
    public static FeatureNotConfiguredException KeyNotHardwareProtected()
    {
        return new FeatureNotConfiguredException(
            $"The protection level '{KeyValueProtection.Hsm}' is not set up correctly in this deployment: its key is not protected by hardware.",
            ErrorCodes.ProtectionNotConfigured);
    }

    public static ServiceUnavailableException KeyEncryptionUnavailable(KeyValueProtection protection, TimeSpan? retryAfter, Exception cause)
    {
        return new ServiceUnavailableException(
            $"The key-encryption key of the '{protection}' level is not available right now.",
            ErrorCodes.KeyEncryptionUnavailable,
            retryAfter,
            cause);
    }

    public static ConflictException ProtectionInUse(KeyValueProtection protection, IReadOnlyDictionary<string, int> countsPerView)
    {
        var detail = string.Join(", ", countsPerView.Select(entry => $"{entry.Key}: {entry.Value}"));
        return new ConflictException(
            $"The protection level '{protection}' is still used by keys of the project ({detail}); change them first.",
            ErrorCodes.ProtectionInUse);
    }

    public static FailedDependencyException CustomerKeyUnavailable(string reason, Exception? cause = null)
    {
        return new FailedDependencyException(
            $"The customer's key is not available: {reason}",
            ErrorCodes.CustomerKeyUnavailable,
            cause);
    }

    // The machine has the scope, but the project limits its secrets to other machines.
    public static AccessDeniedException SecretDeliveryRefused(IReadOnlyList<SecretDeliveryKind> kinds)
    {
        if (!kinds.Contains(SecretDeliveryKind.Certificate))
        {
            return new AccessDeniedException(
                "This project gives its secrets only to federated machines.",
                ErrorCodes.FederationRequired);
        }

        return new AccessDeniedException(
            kinds.Contains(SecretDeliveryKind.Federated)
                ? "This project gives its secrets only to machines that present a certificate (mTLS) and to federated machines."
                : "This project gives its secrets only to machines that present a certificate (mTLS).",
            ErrorCodes.MtlsRequired);
    }

    public static ConflictException SecretDeliveryKindNotAvailable(SecretDeliveryKind kind, SecretDeliveryAvailability availability)
    {
        var machines = kind is SecretDeliveryKind.Federated ? "federated machines" : "machines with a certificate";
        var reason = availability is SecretDeliveryAvailability.NotOffered
            ? "this deployment offers no machine credential kind for them"
            : "the project enables no machine credential kind for them";

        return new ConflictException(
            $"The secrets can't be limited to {machines}: {reason}.",
            ErrorCodes.SecretDeliveryKindNotAvailable);
    }

    // The user may read the secrets, but the actor the token acts through (NoSecretReveal) may not reveal them.
    public static AccessDeniedException ActorRestricted()
    {
        return new AccessDeniedException(
            "The token acts for the person through an actor that may not reveal secrets.",
            ErrorCodes.ActorRestricted);
    }

    // Nor may that actor give the secrets to more machines: by the policy, or by a machine credential kind it enables.
    public static AccessDeniedException ActorMayNotWidenSecretDelivery()
    {
        return new AccessDeniedException(
            "The token acts for the person through an actor that may not give the secrets of the project to more machines. The person can make this change themselves.",
            ErrorCodes.ActorRestricted);
    }

    public static InvalidInputException ProtectionRequired(string key)
    {
        return new InvalidInputException(
            $"The protection level is required to create the key '{key}'.",
            ErrorCodes.ProtectionRequired);
    }

    public static AccessDeniedException SecretRightsRequired(string key)
    {
        return new AccessDeniedException(
            $"The key '{key}' is a secret; the caller has no rights to secrets.");
    }
}

// The ciphertext of a stored version cannot be decrypted (a wrong tag, a missing part, or data moved between keys).
public sealed class KeyValueIntegrityException(string message, Exception? innerException = null)
    : Exception(message, innerException);

// An unexpected failure of the key/value storage (not caused by the input of the request).
public sealed class KeyValueStorageException(string message, HttpStatusCode statusCode)
    : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

// An import document with invalid items; nothing was written. Items carry the error code per key.
public sealed class KeyValueImportInvalidException(string message, IReadOnlyList<KeyValueImportItemResult> items)
    : StorytellerException(message, ErrorCodes.ImportInvalid)
{
    public IReadOnlyList<KeyValueImportItemResult> Items { get; } = items;
}
