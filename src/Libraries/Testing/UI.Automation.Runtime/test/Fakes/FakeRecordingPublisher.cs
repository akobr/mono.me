using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A publisher that keeps what it got and answers one publication per case link (with an error for a case of
// failingCase); onPublish runs on each call.
internal sealed class FakeRecordingPublisher(string system = "Fake", Action? onPublish = null, string? failingCase = null) : ITestRecordingPublisher
{
    private readonly List<RecordingSubmission> submissions = [];

    public string System { get; } = system;

    public IReadOnlyList<RecordingSubmission> Submissions
    {
        get
        {
            lock (submissions)
            {
                return [.. submissions];
            }
        }
    }

    public Task<IReadOnlyList<RecordingPublication>> PublishAsync(RecordingSubmission submission, CancellationToken cancellationToken = default)
    {
        lock (submissions)
        {
            submissions.Add(submission);
        }

        onPublish?.Invoke();
        IReadOnlyList<RecordingPublication> publications = [.. submission.Test.Cases.Select(link => link.Id == failingCase
            ? new RecordingPublication(System, link.Id, $"Recording {submission.Commit}", [], false, Error: "Testiny answered 500")
            : new RecordingPublication(System, link.Id, $"Recording {submission.Commit}", [.. submission.Files.Select(file => file.Name)], false))];
        return Task.FromResult(publications);
    }

    // A reporter provider of the system that also publishes recordings.
    internal sealed class Provider(FakeRecordingPublisher publisher) : ITestRunReporterProvider, ITestRecordingPublisherProvider
    {
        public string System => publisher.System;

        public ITestRunReporter Create(IServiceProvider services, IConfiguration section, TestRunDescriptor run)
        {
            return new FakeReporter();
        }

        public ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section)
        {
            return publisher;
        }
    }
}
