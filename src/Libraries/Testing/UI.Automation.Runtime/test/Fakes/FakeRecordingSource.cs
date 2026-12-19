using System.Text;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A recording source over sets in memory: Sets by case, Contents by locator.
internal sealed class FakeRecordingSource(string system) : ITestRecordingSource
{
    public string System { get; } = system;

    public Dictionary<string, IReadOnlyList<RecordingSet>> Sets { get; } = [];

    public Dictionary<string, string> Contents { get; } = [];

    public Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Sets.TryGetValue(caseId, out var sets) ? sets : (IReadOnlyList<RecordingSet>)[]);
    }

    public Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(Contents[file.Locator])));
    }
}
