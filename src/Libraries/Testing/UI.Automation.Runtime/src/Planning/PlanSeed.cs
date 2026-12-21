namespace _42.Testing.UI.Automation.Runtime.Planning;

// The seed of the run's generated data. Fixed: Execution:Seed set it; otherwise the session drew it, and a comparison of
// two plans leaves it out.
public sealed record PlanSeed(int Value, bool Fixed);
