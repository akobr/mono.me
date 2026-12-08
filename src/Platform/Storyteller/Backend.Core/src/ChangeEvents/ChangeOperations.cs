namespace _42.Platform.Storyteller.ChangeEvents;

// The operations of change entries, as the events name them. An open set: the events carry them as strings, so a new
// one needs no change of the clients, which ignore what they do not know.
public static class ChangeOperations
{
    // Annotations and key/values: a create; an annotation also for an ancestor created on the way.
    public const string Created = "Created";

    // Annotations: the create of a key that was deleted.
    public const string Recreated = "Recreated";

    // Annotations and key/values: an update (or a patch) that changed something.
    public const string Updated = "Updated";

    // Annotations and key/values: a soft delete; configurations: hidden or removed with their annotation, or the force
    // delete of a stored version.
    public const string Deleted = "Deleted";

    // Annotations, configurations (a version restored, or shown again with their annotation) and key/values.
    public const string Restored = "Restored";

    // Annotations and key/values: a permanent delete.
    public const string Purged = "Purged";

    // Configurations: a create or an update.
    public const string Written = "Written";

    // Configurations: a JSON patch.
    public const string Patched = "Patched";

    // Configurations: a clear, which archives the stored version.
    public const string Cleared = "Cleared";

    // Configurations: written by a view import.
    public const string Imported = "Imported";

    // Configurations: a descendant whose cached document the invalidator cleared (Cause Inherited).
    public const string Invalidated = "Invalidated";

    // Key/values: the value protected at another level.
    public const string Reprotected = "Reprotected";
}
