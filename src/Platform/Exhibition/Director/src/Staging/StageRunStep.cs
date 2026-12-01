namespace _42.Platform.Exhibition.Director.Staging;

// A step of the run on stage. It changes while the run plays, always inside the lock of the stage.
internal sealed class StageRunStep
{
    public StageRunStep(StepPlan plan)
    {
        Plan = plan;
    }

    public StepPlan Plan { get; }

    public StepState State { get; set; } = StepState.Pending;

    public WriteRecordView? Apply { get; set; }

    public WriteRecordView? Restore { get; set; }

    public RunStepView ToView()
    {
        return new RunStepView(Plan.Step.Id, Plan.Step.Outcome, State, Apply, Restore);
    }
}
