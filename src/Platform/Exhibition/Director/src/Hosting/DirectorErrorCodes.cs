namespace _42.Platform.Exhibition.Director.Hosting;

// The codes of the Director's problems, which the SPA decides by. PlatformUnavailable is the shared one of every
// service of the exhibition.
public static class DirectorErrorCodes
{
    // No token, or one that the Director does not accept (401).
    public const string Unauthorized = "Unauthorized";

    // The body of a start names no scenario (400).
    public const string InvalidInput = "InvalidInput";

    // The catalog has no scenario of that id (404).
    public const string ScenarioNotFound = "ScenarioNotFound";

    // Another run is on stage, or the stage is still being prepared (409). The problem carries the stage.
    public const string StageBusy = "StageBusy";

    // The platform turned a write of the scenario down; it rests until the next start of the Director (409).
    public const string ScenarioUnavailable = "ScenarioUnavailable";

    // The limits on starts (429, with retryAfterSeconds).
    public const string TooSoon = "TooSoon";
    public const string VisitorLimit = "VisitorLimit";
    public const string ScenarioLimit = "ScenarioLimit";
    public const string DailyLimit = "DailyLimit";

    // The restore of a run that another visitor started (403).
    public const string NotYours = "NotYours";

    // The restore of a run that is not held on stage: it is not applied yet, it is being put back, or it is over (409).
    public const string RunNotApplied = "RunNotApplied";
}
