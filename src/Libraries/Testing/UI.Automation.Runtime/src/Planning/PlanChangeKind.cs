namespace _42.Testing.UI.Automation.Runtime.Planning;

// What a change between two plans is: a test only in the later plan, a test only in the earlier one, or a part of a test
// or of the run that differs.
public enum PlanChangeKind
{
    Added,
    Removed,
    Changed,
}
