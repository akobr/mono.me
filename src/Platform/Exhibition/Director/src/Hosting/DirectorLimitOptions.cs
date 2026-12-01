namespace _42.Platform.Exhibition.Director.Hosting;

// How often runs may start: Director:Limits. The counters live in the memory of one process, so they slow an abuser
// down and are no bound across restarts. What bounds the stage is one run at a time and a signed-in account.
public sealed class DirectorLimitOptions
{
    public const string SectionName = "Director:Limits";

    // Between two starts, whoever starts them.
    public int SecondsBetweenStarts { get; set; } = 20;

    public int RunsPerVisitorPerHour { get; set; } = 10;

    // A day is a day of UTC.
    public int RunsPerScenarioPerDay { get; set; } = 20;

    public int RunsPerDay { get; set; } = 100;
}
