namespace _42.Platform.Journeys.AutomationTests;

// The Journeys section. Read with Settings.Bind<JourneySettings>("Journeys"); the default is in testsettings.json.
public sealed class JourneySettings
{
    public const string Section = "Journeys";

    // How many journeys run at once (JourneyLimit).
    public int MaxParallel { get; set; } = 1;
}
