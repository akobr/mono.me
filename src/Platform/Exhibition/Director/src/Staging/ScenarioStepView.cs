using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Writing;

namespace _42.Platform.Exhibition.Director.Staging;

// A step with the exact calls of its write. Restore is null for a Refused step, which stores nothing.
public sealed record ScenarioStepView(
    string Id,
    string Title,
    string Explain,
    StepOutcome Outcome,
    WriteRequestView Apply,
    WriteRequestView? Restore,
    IReadOnlyList<ScenarioEffect> Effects);
