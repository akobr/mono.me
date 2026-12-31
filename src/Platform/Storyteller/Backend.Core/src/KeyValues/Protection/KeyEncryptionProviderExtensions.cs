namespace _42.Platform.Storyteller.KeyValues.Protection;

public static class KeyEncryptionProviderExtensions
{
    // Whether the recorded key is a former key of the level: the provider names another key for the project now, in the
    // same vault. The envelopes of a former key still open, so a re-wrap can move them. A key in another vault is none
    // (the organization got its own Managed HSM): the provider can't open what it locked.
    public static bool IsFormerKey(this IKeyEncryptionProvider provider, KeyValueScope scope, ProtectionKeyInfo? recorded)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return recorded is not null
            && provider.GetKeyId(scope) is { } current
            && !string.Equals(recorded.KeyId, current, StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(recorded.KeyId, UriKind.Absolute, out var recordedUri)
            && Uri.TryCreate(current, UriKind.Absolute, out var currentUri)
            && string.Equals(recordedUri.Host, currentUri.Host, StringComparison.OrdinalIgnoreCase);
    }
}
