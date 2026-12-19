using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A test management provider that reads cases, publishes and reads recordings, but reports no runs (e.g. the repository
// mode's provider); it keeps the services and section it got last.
internal sealed class FakeCaseProvider(string system) : ITestCaseStepSourceProvider, ITestRecordingPublisherProvider, ITestRecordingSourceProvider
{
    public string System { get; } = system;

    public FakeStepSource Steps { get; } = new(system, new Dictionary<string, IReadOnlyList<TestCaseStep>>());

    public FakeRecordingPublisher Publisher { get; } = new(system);

    public FakeRecordingSource Recordings { get; } = new(system);

    public IServiceProvider? Services { get; private set; }

    public IConfiguration? Section { get; private set; }

    public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
    {
        Keep(services, section);
        return Steps;
    }

    public ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section)
    {
        Keep(services, section);
        return Publisher;
    }

    public ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section)
    {
        Keep(services, section);
        return Recordings;
    }

    private void Keep(IServiceProvider services, IConfiguration section)
    {
        Services = services;
        Section = section;
    }
}
