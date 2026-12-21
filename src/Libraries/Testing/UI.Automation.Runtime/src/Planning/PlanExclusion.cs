namespace _42.Testing.UI.Automation.Runtime.Planning;

// A not-in-parallel constraint: the test runs with no other test of one of its keys; with no keys it runs alone. Order:
// its position among the tests of the key, null for the engine's default.
public sealed record PlanExclusion(IReadOnlyList<string> Keys, int? Order = null);
