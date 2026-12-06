namespace _42.Platform.Storyteller.ChangeEvents;

// Section "ChangeEvents". Everything is off unless Enabled is set: then every mutation writes its change record in the
// batch of its change.
public class ChangeEventsOptions
{
    public const string SectionName = "ChangeEvents";

    public const int MinRecordRetentionHours = 24;
    public const int MaxRecordRetentionHours = 720;

    // Above the 23 hours of the delivery retries, so a page that keeps failing is still in the log at its last attempt.
    public const int MinEventRetentionHours = 48;
    public const int MaxEventRetentionHours = 720;

    public const int MaxAllowedWatchWaitSeconds = 120;

    public const int MinWatchPollIntervalMilliseconds = 1_000;
    public const int MaxWatchPollIntervalMilliseconds = 10_000;

    public const int MaxAllowedEventsPerPage = 500;

    public const int MaxAllowedConcurrentWatchesPerProject = 100;

    public bool Enabled { get; set; }

    // How long a change record stays in the container organizations: a trigger that is off for longer loses records.
    public int RecordRetentionHours { get; set; } = 168;

    // How long the events stay in a view's log, where the watch and the deliveries read them.
    public int EventRetentionHours { get; set; } = 168;

    // How long a watch waits for events when the request does not say, at most MaxWatchWaitSeconds.
    public int DefaultWatchWaitSeconds { get; set; } = 25;

    public int MaxWatchWaitSeconds { get; set; } = 60;

    // How often an instance reads the head of a watched view while anyone waits on it.
    public int WatchPollIntervalMilliseconds { get; set; } = 2_000;

    public int MaxEventsPerPage { get; set; } = 100;

    // Waiting watches per project and instance; each holds one of the instance's few HTTP slots.
    public int MaxConcurrentWatchesPerProject { get; set; } = 10;

    public ChangeEventWebhookOptions Webhooks { get; set; } = new();

    public ChangeEventGridOptions EventGrid { get; set; } = new();

    public TimeSpan RecordRetention => TimeSpan.FromHours(RecordRetentionHours);

    public TimeSpan EventRetention => TimeSpan.FromHours(EventRetentionHours);
}
