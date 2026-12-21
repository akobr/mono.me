namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// The cases of LocalProvider: SCH-TYP-06, with the alias 491.
internal sealed class LocalCases : ILocalTestCaseStepSource
{
    public string System => "Local";

    public string? FindCaseId(string id)
    {
        return id.Trim() is "SCH-TYP-06" or "491" ? "SCH-TYP-06" : null;
    }

    public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<TestCaseStep>>(FindCaseId(testCaseId) is null ? [] : [new TestCaseStep(1, "Run it", "It runs")]);
    }
}
