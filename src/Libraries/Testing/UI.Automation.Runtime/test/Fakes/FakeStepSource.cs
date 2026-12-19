using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A step source over a dictionary of cases, counting its reads; Fail makes every read throw. Aliases resolve an id to its
// case, which GetCaseAsync names by its own id (as repository mode's links: { testiny: 491 }).
internal sealed class FakeStepSource(string system, IReadOnlyDictionary<string, IReadOnlyList<TestCaseStep>> cases) : ITestCaseStepSource
{
    private int reads;

    public string System { get; } = system;

    public int Reads => Volatile.Read(ref reads);

    public Exception? Fail { get; set; }

    // The title and link of a case for GetCaseAsync; a case without them gives its steps alone.
    public Dictionary<string, (string Title, Uri Url)> Details { get; } = [];

    // The case's id of an alias.
    public Dictionary<string, string> Aliases { get; } = [];

    public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref reads);
        if (Fail is { } failure)
        {
            return Task.FromException<IReadOnlyList<TestCaseStep>>(failure);
        }

        return Task.FromResult(cases.TryGetValue(Aliases.GetValueOrDefault(testCaseId, testCaseId), out var steps) ? steps : (IReadOnlyList<TestCaseStep>)[]);
    }

    public async Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        var steps = await GetStepsAsync(testCaseId, cancellationToken);
        var id = Aliases.GetValueOrDefault(testCaseId, testCaseId);
        return Details.TryGetValue(id, out var details)
            ? new TestCaseDetails(id, details.Title, details.Url, steps)
            : new TestCaseDetails(id, null, null, steps);
    }

    // A reporter provider of the system that also reads its steps; Refuse makes CreateStepSource throw.
    internal sealed class Provider(FakeStepSource source) : ITestRunReporterProvider, ITestCaseStepSourceProvider
    {
        public string System => source.System;

        public string? Refuse { get; init; }

        public IConfiguration? Section { get; private set; }

        public ITestRunReporter Create(IServiceProvider services, IConfiguration section, TestRunDescriptor run)
        {
            return new FakeReporter();
        }

        public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
        {
            if (Refuse is { } message)
            {
                throw new InvalidOperationException(message);
            }

            Section = section;
            return source;
        }
    }
}
