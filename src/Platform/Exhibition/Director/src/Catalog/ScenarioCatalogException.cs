namespace _42.Platform.Exhibition.Director.Catalog;

// The catalog breaks one of its rules. The service does not start with it: a scenario that is wrong would be played
// on the stage that everyone shares.
public sealed class ScenarioCatalogException : Exception
{
    public ScenarioCatalogException(string fileName, string rule)
        : base($"The catalog of scenarios is not valid. {fileName}: {rule}")
    {
        FileName = fileName;
        Rule = rule;
    }

    // The file that breaks the rule.
    public string FileName { get; }

    // The rule, with the place in the file.
    public string Rule { get; }
}
