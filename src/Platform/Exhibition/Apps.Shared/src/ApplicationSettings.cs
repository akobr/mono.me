namespace _42.Platform.Exhibition.Apps.Shared;

// The Application of the tenant: application.* of its document. An Application has an url, a workspace or a license
// server; the ones it does not have are absent.
public sealed record ApplicationSettings(string? Name, string? Version, string? Url, string? Workspace, string? LicenseServer);
