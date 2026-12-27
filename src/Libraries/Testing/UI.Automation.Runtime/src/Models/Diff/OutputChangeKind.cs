namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// What a difference between the outputs of two recordings is.
public enum OutputChangeKind
{
    // Lines of a value.
    Lines,

    // An observation that only the head has.
    Added,

    // An observation that only the base has.
    Removed,

    // An observation of another kind, such as an ARIA snapshot where a value was.
    AnotherKind,

    // A command with another name and the same output, or an observation whose name has the wrong one of two generated
    // names.
    Renamed,

    // Another address at the end of a step. The snapshots of two pages are not compared.
    AnotherPage,

    // A step that only the head has.
    StepAdded,

    // A step that only the base has.
    StepRemoved,

    // A step at another place of the test.
    StepMoved,

    // A step of the same number of the case with nothing else in common.
    StepReplaced,

    // A step of one recording that the other one did not reach, because it failed before.
    StepNotReached,
}
