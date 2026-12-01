namespace _42.Platform.Exhibition.Director.Staging;

// The answer of GET /api/scenarios: the catalog as it will be played, with the calls that each step makes.
public sealed record ScenariosView(StageTargetView Stage, IReadOnlyList<ScenarioView> Scenarios, DateTimeOffset Now);
