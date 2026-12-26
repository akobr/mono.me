namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// What a step of two recordings is: in both at its place, only in the newer one, only in the older one, in both at
// another place, only in one of them where the other has another step of the same number, or not reached because the
// other recording failed before it.
internal enum StepStatus
{
    Paired,
    Added,
    Removed,
    Moved,
    Replaced,
    NotReached,
}
