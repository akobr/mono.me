namespace _42.Platform.Exhibition.Director.Staging;

// Where the stage is. The SPA builds its links to the admin UI from it.
public sealed record StageTargetView(string Organization, string Project, string View);
