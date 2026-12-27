namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

internal sealed record StorageRequest(Uri Uri, string Body, bool IsOnlyForNew)
{
    public bool IsNewTable => Uri.AbsolutePath == "/Tables";

    public bool IsNewContainer => Uri.Query.Contains("restype=container", StringComparison.Ordinal);

    public bool IsUpload => Uri.Host.Contains(".blob.", StringComparison.Ordinal) && !IsNewContainer;

    public bool IsRow => Uri.AbsolutePath.StartsWith("/Crumbs", StringComparison.Ordinal);
}
