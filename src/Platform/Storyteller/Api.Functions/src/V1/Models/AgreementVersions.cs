namespace _42.Platform.Storyteller.Api.V1.Models;

// The versions of the Customer License Agreement and the Data Processing Agreement that the client showed the person
// (GET v1/access/agreements): the body of their acceptance and of the join of the exhibition. Only the current ones are
// accepted; missing versions are outdated ones (409 AgreementVersionsOutdated).
public record class AgreementVersions
{
    public string? CustomerLicenseVersion { get; init; }

    public string? DataProcessingVersion { get; init; }
}
