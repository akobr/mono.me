namespace _42.Platform.Journeys.AutomationTests;

// The key of the section Target that only the journeys have. PlatformTarget reads the other keys of the section. Read
// with Settings.Bind<JourneyTarget>("Target"); the default is in testsettings.json.
public sealed class JourneyTarget
{
    // The Storyteller API of the admin UI at Target:BaseUrl, with /api, for example http://127.0.0.1:7071/api: sform's
    // STORYTELLER_ENDPOINT and the base address of the journeys' HTTP client.
    public string ApiBaseUrl { get; set; } = string.Empty;
}
