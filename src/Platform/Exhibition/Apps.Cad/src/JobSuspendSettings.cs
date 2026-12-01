namespace _42.Platform.Exhibition.Apps.Cad;

// job.suspend: until when the worker holds an object, and for how long at most. The hang time is no value of the
// JobInstance itself: it is bound to physics.gravityDelayMs of the configuration that the JobInstance inherits.
public sealed record JobSuspendSettings(string? Until, int? HangTimeMs);
