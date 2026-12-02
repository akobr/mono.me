using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A step source over a dictionary of cases, counting its reads; Fail makes every read throw.
internal sealed class FakeStepSource(string system, IReadOnlyDictionary<string, IReadOnlyList<TestCaseStep>> cases) : ITestCaseStepSource
{
    private int reads;

    public string System { get; } = system;

    public int Reads => Volatile.Read(ref reads);

    public Exception? Fail { get; set; }

    public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref reads);
        if (Fail is { } failure)
        {
            return Task.FromException<IReadOnlyList<TestCaseStep>>(failure);
        }

        return Task.FromResult(cases.TryGetValue(testCaseId, out var steps) ? steps : (IReadOnlyList<TestCaseStep>)[]);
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
