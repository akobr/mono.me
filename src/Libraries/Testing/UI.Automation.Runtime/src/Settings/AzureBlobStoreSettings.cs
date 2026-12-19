namespace _42.Testing.UI.Automation.Runtime.Settings;

// Recording:Store:AzureBlob: the recording store in an Azure Blob container (Recording:Store:Kind AzureBlob, the store of
// the package 42.Testing.UI.Automation.Storage.AzureBlob). The runtime checks that ContainerUrl, or ConnectionString
// with Container, is set; the store reads them.
public sealed class AzureBlobStoreSettings
{
    // The container's URL, with DefaultAzureCredential (Storage Blob Data Contributor to write, Reader to read). A query
    // (a SAS) is masked in logs and reports.
    public string? ContainerUrl { get; set; }

    // A secret: set it only in the user secrets or UITESTS_Recording__Store__AzureBlob__ConnectionString.
    public string? ConnectionString { get; set; }

    // The container's name, with ConnectionString; ContainerUrl names its own.
    public string? Container { get; set; }
}
