namespace _42.Testing.UI.Automation.Runtime.Planning;

// The parallel constraints the engine was told for a test, all of them: the engine may use only some (TUnit 1.78 uses
// the first of each kind), and that rule is the engine's. Limiter depends on the settings (BrowserStack's session
// limit). DependsOn: the ids of the tests it waits for, the indirect ones too; a test outside the run keeps the
// engine's id.
public sealed record PlanConstraints(
    IReadOnlyList<PlanExclusion>? NotInParallel = null,
    IReadOnlyList<PlanGroup>? ParallelGroups = null,
    PlanLimiter? Limiter = null,
    IReadOnlyList<string>? DependsOn = null);
