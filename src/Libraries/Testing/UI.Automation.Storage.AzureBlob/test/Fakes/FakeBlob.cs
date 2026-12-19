using System.Text;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// A block blob of FakeBlobService.
internal sealed record FakeBlob(byte[] Content, string? ContentType, DateTimeOffset LastModified, string ETag, IReadOnlyDictionary<string, string> Metadata)
{
    public string Text => Encoding.UTF8.GetString(Content);
}
