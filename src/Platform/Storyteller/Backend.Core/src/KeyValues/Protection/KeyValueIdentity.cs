namespace _42.Platform.Storyteller.KeyValues.Protection;

// The project a key-encryption key belongs to. Instance is the project's instance (AccessPointEntity.Instance), null only
// for a project created before instances: a project of a purged name gets another instance, and so other keys. There is
// no default, so every scope comes from IKeyValuePolicyStore.GetScopeAsync (or ListAsync), never from the names alone.
public sealed record KeyValueScope(string Organization, string Project, string? Instance);

// The place of one stored version; the ciphertext is bound to it. Key is the normalized (lower-cased) key. It names no
// key-encryption key: that needs the project's instance (KeyValueScope).
public sealed record KeyValueIdentity(string Organization, string Project, string View, string Key, ulong Version);
