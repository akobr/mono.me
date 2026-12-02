namespace _42.Platform.Exhibition.Director.Catalog;

public sealed record ScenarioStep(
    string Id,
    string Title,
    string Explain,
    StepOutcome Outcome,
    ScenarioWrite Write,
    IReadOnlyList<ScenarioEffect> Effects);
