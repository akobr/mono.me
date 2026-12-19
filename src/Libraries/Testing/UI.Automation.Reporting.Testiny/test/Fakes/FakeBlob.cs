namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;

// A blob that FakeTestiny keeps: an attachment of a case, with the ids that GET /blob/raw/{id}/{blobId} takes.
internal sealed record FakeBlob(long Id, string BlobId, string FileName, byte[] Content)
{
    public string? Title { get; init; }
}
