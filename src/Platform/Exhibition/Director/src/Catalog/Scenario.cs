namespace _42.Platform.Exhibition.Director.Catalog;

// One scenario of the catalog, as its file describes it.
public sealed record Scenario(
    string Id,
    string Title,
    string Teaser,
    string Story,
    string Level,
    string Summary,
    int HoldSeconds,
    IReadOnlyList<ScenarioStep> Steps,
    IReadOnlyList<ScenarioAdminLink> Admin);
