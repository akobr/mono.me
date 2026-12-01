namespace _42.Platform.Exhibition.Apps.Shared;

// Exhibition:Director: where the application asks whether the stage is live. Without the address the stage is never
// live, and the application reads at its idle speed.
public sealed class ExhibitionDirectorOptions
{
    public const string SectionName = "Exhibition:Director";

    // The base address of the Director, as https://director.example. Its GET /api/stage is asked.
    public string? Url { get; set; }
}
