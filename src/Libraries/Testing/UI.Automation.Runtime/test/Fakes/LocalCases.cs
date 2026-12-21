namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// The cases of LocalProvider: SCH-TYP-06, with the alias 491. FindFails makes every FindCaseId throw.
internal sealed class LocalCases(string system = "Local") : ILocalTestCaseStepSource
{
    public string System { get; } = system;

    public Exception? FindFails { get; init; }

    public string? FindCaseId(string id)
    {
        if (FindFails is { } failure)
        {
            throw failure;
        }

        return id.Trim() is "SCH-TYP-06" or "491" ? "SCH-TYP-06" : null;
    }

    public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<TestCaseStep>>(FindCaseId(testCaseId) is null ? [] : [new TestCaseStep(1, "Run it", "It runs")]);
    }
}
