namespace _42.Platform.Exhibition.Director.Staging;

// The run on stage. It changes while it plays, always inside the lock of the stage; what leaves the stage is a view.
internal sealed class StageRun
{
    private readonly TaskCompletionSource _holdEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public StageRun(string id, ScenarioPlan scenario, string owner, DateTimeOffset startedAt)
    {
        Id = id;
        Scenario = scenario;
        Owner = owner;
        StartedAt = startedAt;
        Steps = scenario.Steps.Select(step => new StageRunStep(step)).ToList();
    }

    public string Id { get; }

    public ScenarioPlan Scenario { get; }

    // The visitor who started it, as the salted hash of the subject. It never leaves the process.
    public string Owner { get; }

    public DateTimeOffset StartedAt { get; }

    public IReadOnlyList<StageRunStep> Steps { get; }

    public RunState State { get; set; } = RunState.Applying;

    public bool Restoring { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }

    public DateTimeOffset? RestoresAt { get; set; }

    public DateTimeOffset? RestoredAt { get; set; }

    public RunErrorView? Error { get; set; }

    // Completes when the hold ends before its time: its visitor puts the run back, or the service stops.
    public Task HoldEnded => _holdEnded.Task;

    public void EndHold()
    {
        _holdEnded.TrySetResult();
    }

    public StageRunStep Find(StepPlan plan)
    {
        return Steps.First(step => ReferenceEquals(step.Plan, plan));
    }

    public RunView ToView()
    {
        return new RunView(
            Id,
            Scenario.Id,
            State,
            Restoring,
            StartedAt,
            AppliedAt,
            RestoresAt,
            RestoredAt,
            Error,
            Steps.Select(step => step.ToView()).ToList());
    }
}
