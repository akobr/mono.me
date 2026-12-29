namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A test of a case, as the suite has it or as test-cases.md lists it (CaseListCheck): the id of the case, the test as
// "<Class>.<Method>", or "<Class>.<Method>(<variant>)" with a JSON model, and the reason of its [NoInputModel], null
// without one.
public sealed record ListedCase(string Id, string Test, string? Reason = null);
