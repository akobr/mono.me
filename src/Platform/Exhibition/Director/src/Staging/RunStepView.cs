using _42.Platform.Exhibition.Director.Catalog;

namespace _42.Platform.Exhibition.Director.Staging;

// A step of a run: the state of its write, and the record of the apply and of the restore once each was sent.
public sealed record RunStepView(string Id, StepOutcome Outcome, StepState State, WriteRecordView? Apply, WriteRecordView? Restore);
