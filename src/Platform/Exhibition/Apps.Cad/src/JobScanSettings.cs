namespace _42.Platform.Exhibition.Apps.Cad;

// job.scan: the kinds of objects the worker looks for over a ledge, and from which weight it bothers.
public sealed record JobScanSettings(IReadOnlyList<string>? Objects, int? MinWeightKg, int? IntervalSeconds);
