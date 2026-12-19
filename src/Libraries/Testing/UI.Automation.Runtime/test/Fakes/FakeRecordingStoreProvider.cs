using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// A store provider of the kind (AzureBlob by default) over a store in memory; it keeps the section it got, and Refuse
// makes Create throw.
internal sealed class FakeRecordingStoreProvider(string kind = "AzureBlob") : IRecordingStoreProvider
{
    public string Kind { get; } = kind;

    public MemoryRecordingStore Store { get; } = new(kind);

    public string? Refuse { get; init; }

    public IConfiguration? Section { get; private set; }

    public IRecordingStore Create(IServiceProvider services, IConfiguration section)
    {
        if (Refuse is { } message)
        {
            throw new InvalidOperationException(message);
        }

        Section = section;
        return Store;
    }
}
