namespace _42.Platform.Storyteller.Deleting;

// When a failed purge is tried again, by its failures in a row: 1, 5, 15 and 60 minutes, then every 6 hours. A run that
// saves progress resets the count, and re-claiming a job whose run crashed counts as a failure, so a crash that repeats
// does not loop every few minutes.
public static class DeletionBackoff
{
    private static readonly TimeSpan[] Steps =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(60),
    ];

    public static TimeSpan Ceiling { get; } = TimeSpan.FromHours(6);

    // The wait after the given number of failures in a row (the first failure is 1; less counts as 1).
    public static TimeSpan DelayAfter(int failures)
    {
        var index = Math.Max(1, failures) - 1;
        return index < Steps.Length ? Steps[index] : Ceiling;
    }

    public static DateTimeOffset NextAttemptAt(DateTimeOffset now, int failures) => now + DelayAfter(failures);
}
