namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

// An answer as the applications have them: an enum, a member that is null, a time and settings by their paths.
internal sealed record Sample(
    string TenantKey,
    SampleStatus Status,
    string? Error,
    DateTimeOffset ReadAt,
    IReadOnlyDictionary<string, object?> Settings)
{
    public static Sample Create()
    {
        return new Sample(
            "exe.acme.crm.rocket-skates",
            SampleStatus.ScheduledLater,
            null,
            new DateTimeOffset(2026, 12, 1, 11, 0, 3, TimeSpan.FromHours(1)),
            new Dictionary<string, object?> { ["tickets.prefix"] = "BOOM", ["Seats"] = 3 });
    }
}
