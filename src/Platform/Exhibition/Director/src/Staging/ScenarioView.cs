using _42.Platform.Exhibition.Director.Catalog;

namespace _42.Platform.Exhibition.Director.Staging;

// A scenario of the catalog for the SPA. Unavailable says in words why it cannot be started, and is null while it can.
public sealed record ScenarioView(
    string Id,
    string Title,
    string Teaser,
    string Story,
    string Level,
    string Summary,
    int HoldSeconds,
    bool Available,
    string? Unavailable,
    IReadOnlyList<ScenarioStepView> Steps,
    IReadOnlyList<ScenarioAdminLink> Admin);
