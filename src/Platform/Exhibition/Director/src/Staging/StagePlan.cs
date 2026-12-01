using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Director.Writing;

using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Director.Staging;

// The catalog bound to the stage: every write of it as a call of the platform in the stage's view. Built once.
internal sealed class StagePlan
{
    private readonly Dictionary<string, ScenarioPlan> _byId;

    public StagePlan(ScenarioCatalog catalog, IOptions<DirectorStageOptions> options)
    {
        var stage = options.Value;

        Target = new StageTargetView(stage.Organization, stage.Project, stage.View);
        Baseline = catalog.Baseline.Select(write => PlannedWrite.Create(stage, write.Kind, write.Key, write.Apply)).ToList();
        Scenarios = catalog.Scenarios.Select(scenario => Plan(scenario, stage)).ToList();
        _byId = Scenarios.ToDictionary(scenario => scenario.Id, StringComparer.Ordinal);
    }

    public StageTargetView Target { get; }

    // The writes of the baseline, which are applied only.
    public IReadOnlyList<PlannedWrite> Baseline { get; }

    // In the order of the catalog.
    public IReadOnlyList<ScenarioPlan> Scenarios { get; }

    public ScenarioPlan? Find(string? id)
    {
        return id is not null && _byId.TryGetValue(id, out var scenario) ? scenario : null;
    }

    private static ScenarioPlan Plan(Scenario scenario, DirectorStageOptions stage)
    {
        var steps = scenario.Steps
            .Select(step => new StepPlan(
                step,
                PlannedWrite.Create(stage, step.Write.Kind, step.Write.Key, step.Write.Apply),
                step.Write.Restore is { } restore ? PlannedWrite.Create(stage, step.Write.Kind, step.Write.Key, restore) : null))
            .ToList();

        var view = new ScenarioView(
            scenario.Id,
            scenario.Title,
            scenario.Teaser,
            scenario.Story,
            scenario.Level,
            scenario.Summary,
            scenario.HoldSeconds,
            Available: true,
            Unavailable: null,
            steps.Select(step => new ScenarioStepView(
                step.Step.Id,
                step.Step.Title,
                step.Step.Explain,
                step.Step.Outcome,
                step.Apply.ToView(),
                step.Restore?.ToView(),
                step.Step.Effects)).ToList(),
            scenario.Admin);

        return new ScenarioPlan(scenario, steps, view);
    }
}
