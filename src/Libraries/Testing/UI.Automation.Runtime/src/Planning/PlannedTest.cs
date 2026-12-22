namespace _42.Testing.UI.Automation.Runtime.Planning;

// One test of a plan. Id: TestIdentity.Id. Categories: the engine's, the $labels of a variant among them. Cases: the
// canonical case ids by system (PlanCases), empty for a test without a case. Reported: false for a test of an
// [Unreported] class, which runs but is not in results.jsonl. Variant: the $name of its JSON models' variant. Skip: the
// reason of a skip known before the first test. Constraints: its parallel constraints, null without any. Model: the
// ModelHash of its variant ("sha256:…"), the hash its input.json declares; null for a test without JSON models.
// Fixtures: the keys of the shared fixtures its class reads, null without any; a member of its own, because a fixture
// does not limit what runs in parallel.
public sealed record PlannedTest(
    string Id,
    IReadOnlyList<string> Categories,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Cases,
    bool Reported,
    string? Variant = null,
    string? Skip = null,
    PlanConstraints? Constraints = null,
    string? Model = null,
    IReadOnlyList<string>? Fixtures = null);
