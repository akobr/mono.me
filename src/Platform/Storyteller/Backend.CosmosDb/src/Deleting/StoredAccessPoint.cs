using _42.Platform.Storyteller.Entities.Access;

namespace _42.Platform.Storyteller.Deleting;

// An access point as stored, with the ETag of the read, for a write guarded by it.
internal sealed record StoredAccessPoint(AccessPointEntity Entity, string ETag);
