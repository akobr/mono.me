namespace _42.Platform.Exhibition.Director.Hosting;

// The view that the Director writes and the applications read: Director:Stage. The view default of the exhibition
// stays what its seed holds, so the stage is a view of its own.
public sealed class DirectorStageOptions
{
    public const string SectionName = "Director:Stage";

    // The view that only a developer's own platform may use as a stage.
    public const string DefaultViewName = "default";

    public string Organization { get; set; } = "fourth-wall";

    public string Project { get; set; } = "toons-and-tyrants";

    public string View { get; set; } = "stage";
}
