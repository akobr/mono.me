namespace _42.Crumble;

/// <summary>
/// Starts the crumb on a schedule. The crumb takes a <see cref="DateTime"/>, the time when it was due, in UTC.
/// </summary>
/// <remarks>Nothing waits for the crumb. When it fails, a second try is not promised.</remarks>
/// <param name="cron">
/// The schedule as a CRON expression with five fields: minute, hour, day of the month, month and day of the week.
/// </param>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class TimeEventAttribute(string cron) : EventAttribute
{
    /// <summary>The schedule as a CRON expression.</summary>
    public string Cron { get; } = cron ?? throw new ArgumentNullException(nameof(cron), "Cron expression cannot be null.");

    /// <summary>The id of the time zone of the schedule, such as <c>Europe/Prague</c>. Without one it is UTC.</summary>
    public string? TimeZone { get; set; }
}
