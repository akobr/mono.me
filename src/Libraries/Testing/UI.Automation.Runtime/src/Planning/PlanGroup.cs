namespace _42.Testing.UI.Automation.Runtime.Planning;

// A parallel group: the tests of the group run together, and apart from the others, in the group's Order.
public sealed record PlanGroup(string Name, int Order);
