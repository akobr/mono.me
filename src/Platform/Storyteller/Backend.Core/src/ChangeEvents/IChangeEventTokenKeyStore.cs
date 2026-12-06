namespace _42.Platform.Storyteller.ChangeEvents;

// The one key the resume tokens of the watch are sealed with, shared by every instance (a token issued by one instance
// is read by another). Deleting it makes every outstanding token invalid (400): the watchers start again from the head.
public interface IChangeEventTokenKeyStore
{
    // Null while no key is stored.
    Task<byte[]?> GetAsync(CancellationToken cancellationToken = default);

    // Stores the key unless one exists. False when another instance stored one first; read that one instead.
    Task<bool> TryCreateAsync(byte[] key, CancellationToken cancellationToken = default);
}
