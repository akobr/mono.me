namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A sketch of the guide, <!-- sketch: Phase N --> at its line of the chapter (the chapter's path from the repository,
// with '/'): code of a phase that is still to come, which that phase replaces with an excerpt.
public sealed record GuideSketch(string Chapter, int Line, int Phase)
{
    public override string ToString()
    {
        return $"{Chapter}:{Line}: Phase {Phase}";
    }
}
