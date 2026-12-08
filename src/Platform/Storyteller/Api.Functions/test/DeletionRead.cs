namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// One read of the deletion state: the target, and whether a copy of up to a minute was allowed (machines only).
internal sealed record DeletionRead(string Organization, string? Project, bool AllowCached);
