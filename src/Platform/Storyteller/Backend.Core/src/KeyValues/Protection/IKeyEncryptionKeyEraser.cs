namespace _42.Platform.Storyteller.KeyValues.Protection;

// Deletes the key-encryption keys of a purged project at one protection level (Standard, Hsm), so no envelope of the
// project can be decrypted again. The candidates are the keys the policy recorded and the names derived from the scope
// (with and without its instance), deduplicated by vault and name; a key already deleted counts as deleted. A
// customer's key (Byok) is never touched: the purge only forgets its policy.
public interface IKeyEncryptionKeyEraser
{
    // Returns how many keys it deleted.
    Task<int> DeleteProjectKeysAsync(KeyValueScope scope, KeyValuePolicy? policy, CancellationToken cancellationToken = default);
}
