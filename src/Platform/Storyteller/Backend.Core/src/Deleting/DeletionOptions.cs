namespace _42.Platform.Storyteller.Deleting;

// The settings of deleting organizations, projects and views (section "Deletion"), checked on start: a value out of
// range stops the API and DbCreator. The fixed times are in DeletionTiming.
public class DeletionOptions
{
    public const string SectionName = "Deletion";

    public const int MinRetentionDays = 0;
    public const int MaxRetentionDays = 365;

    // Not lower: a purge waits for the charge of a whole batch (100 deletes, about 1,000 RU, 5,000 of large configurations)
    // before it saves its checkpoint, so at a few RU/s one wait would outlast the slice and the lease of DeletionTiming.
    public const int MinMaxRequestUnitsPerSecond = 50;
    public const int MaxMaxRequestUnitsPerSecond = 10_000;

    // The restore window: PurgeAfter = DeletedAt + RetentionDays. 0 is not special: the purge starts once the settling
    // time of DeletionTiming has passed.
    public int RetentionDays { get; set; } = 14;

    // The purge's budget of request units per second for the whole deployment: one timer runs one purge at a time, and
    // it waits after every query page and batch as long as their charge takes at this rate (RequestUnitPacer).
    public int MaxRequestUnitsPerSecond { get; set; } = 200;

    public TimeSpan Retention => TimeSpan.FromDays(RetentionDays);

    public bool IsRetentionValid => RetentionDays is >= MinRetentionDays and <= MaxRetentionDays;

    public bool IsBudgetValid => MaxRequestUnitsPerSecond is >= MinMaxRequestUnitsPerSecond and <= MaxMaxRequestUnitsPerSecond;
}
