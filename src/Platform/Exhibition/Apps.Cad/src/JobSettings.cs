namespace _42.Platform.Exhibition.Apps.Cad;

// job of the tenant's JobInstance of the GravitySuspensionWorker, which is a document of its own: what the worker
// scans for, how long it holds what it found, and what it does then.
public sealed record JobSettings(JobScanSettings? Scan, JobSuspendSettings? Suspend, string? OnTimeout);
