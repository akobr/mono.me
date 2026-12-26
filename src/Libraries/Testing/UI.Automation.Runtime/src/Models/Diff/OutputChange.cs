namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// One difference between the outputs of two recordings (OutputModelDiff), as the recording player shows it: told once, at
// the first step that has it. Step: that step in the head, or in the base for a step that only the base has.
public sealed record OutputChange(OutputChangeKind Kind, OutputChangeStep Step)
{
    // The step of the base that was moved or replaced.
    public OutputChangeStep? PreviousStep { get; init; }

    // The observation, null for a step itself.
    public string? Observation { get; init; }

    // The name of a renamed command in the base, also when its output differs.
    public string? PreviousObservation { get; init; }

    // The value inside the observation, such as $.stdout; null for a whole step or observation.
    public string? Path { get; init; }

    // The lines of the base that are gone and the head's that came, as the files have them: of a value, of a whole
    // observation, the two names of a renamed command, the two addresses of another page, or the names of the
    // observations of a step.
    public IReadOnlyList<string> Removed { get; init; } = [];

    public IReadOnlyList<string> Added { get; init; } = [];

    // Up to 3 lines of the head before and after the changed ones.
    public IReadOnlyList<string> LinesBefore { get; init; } = [];

    public IReadOnlyList<string> LinesAfter { get; init; } = [];

    // Why the lines are a change that differ in generated names alone; null for any other change.
    public OutputChangeReason? Why { get; init; }

    // Whether the lines are inside a region of toasts, which come and go with the time.
    public bool Toast { get; init; }

    // Whether it is a change of the test or the product: a toast, another order of generated names and a step that was not
    // reached are none.
    public bool Counts { get; init; } = true;

    // Whether the recording left lines of the observation out in one of the two, so a difference in them is not seen.
    public bool Cut { get; init; }

    // The later steps that have the same difference again, and those that have nearly the same.
    public IReadOnlyList<OutputChangeStep> AlsoIn { get; init; } = [];

    public IReadOnlyList<OutputChangeStep> NearlyIn { get; init; } = [];
}
