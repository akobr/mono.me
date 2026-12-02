namespace _42.Platform.Exhibition.Director.Catalog;

// Where the files of the catalog come from. The service reads them from its own assembly; a test gives broken ones.
public interface IScenarioSource
{
    IReadOnlyList<ScenarioFile> Read();
}
