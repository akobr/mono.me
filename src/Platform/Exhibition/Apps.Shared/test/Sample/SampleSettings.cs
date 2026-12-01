namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;

// The seats of the AppUsage, the motto of the Company, and the hang time of the tenant's JobInstance when the
// application reads one. Each is absent where the document has none.
internal sealed record SampleSettings(int? Seats, string? Motto, int? HangTimeMs);
