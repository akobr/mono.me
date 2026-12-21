namespace _42.Crumble.SourceGenerator.UnitTests;

public class KeyedCrumbs
{
    [Crumb]
    public void NoParameter()
    {
    }

    [Crumb]
    public string OneParameter(string input) => input;

    [Crumb(Key = "explicit")]
    public void Explicit()
    {
    }
}
