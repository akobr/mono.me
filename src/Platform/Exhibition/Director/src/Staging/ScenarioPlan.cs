using _42.Platform.Exhibition.Director.Catalog;

namespace _42.Platform.Exhibition.Director.Staging;

// A scenario of the catalog as the stage plays it, and as the SPA lists it.
internal sealed record ScenarioPlan(Scenario Scenario, IReadOnlyList<StepPlan> Steps, ScenarioView View)
{
    public string Id => Scenario.Id;

    public TimeSpan Hold => TimeSpan.FromSeconds(Scenario.HoldSeconds);
}
