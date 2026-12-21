using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Azure.Storage.Blobs;

namespace _42.Testing.UI.Automation.Storage.AzureBlob;

// The section Recording:Store:AzureBlob. ContainerUrl: the container's URL, e.g.
// https://<account>.blob.core.windows.net/recordings, signed in with DefaultAzureCredential (Storage Blob Data
// Contributor to write, Reader to read), or by the SAS of its query (sig=…), which is then its only credential.
// ConnectionString: a secret (only in the user secrets or UITESTS_Recording__Store__AzureBlob__ConnectionString), the
// account and its credential, e.g. an account key, or UseDevelopmentStorage=true for Azurite; it wins over ContainerUrl,
// and its container is Container, else the one ContainerUrl names. No message shows the connection string or the query
// of the URL.
public sealed partial class AzureBlobStoreOptions
{
    public const string SectionName = "Recording:Store:AzureBlob";

    public string? ContainerUrl { get; set; }

    public string? ConnectionString { get; set; }

    // The container's name, with ConnectionString; ContainerUrl names its own.
    public string? Container { get; set; }

    // The problems of the settings, each naming its key under the given section path.
    public IReadOnlyList<string> Validate(string sectionPath)
    {
        ArgumentNullException.ThrowIfNull(sectionPath);

        var errors = new List<string>();
        var hasUrl = !string.IsNullOrWhiteSpace(ContainerUrl);
        var hasConnectionString = !string.IsNullOrWhiteSpace(ConnectionString);
        if (!hasUrl && !hasConnectionString)
        {
            errors.Add($"{sectionPath}:ContainerUrl (with DefaultAzureCredential, or a SAS in its query) or {sectionPath}:ConnectionString (only in the user secrets or UITESTS_{sectionPath.Replace(":", "__", StringComparison.Ordinal)}__ConnectionString) is required.");
            return errors;
        }

        string? urlContainer = null;
        if (hasUrl)
        {
            if (!TryParseUrl(out var url) || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
            {
                errors.Add($"{sectionPath}:ContainerUrl must be an absolute http or https URL; it is '{Masked(ContainerUrl!)}'.");
            }
            else
            {
                var parts = new BlobUriBuilder(url);
                urlContainer = parts.BlobContainerName;
                if (string.IsNullOrEmpty(urlContainer) || !string.IsNullOrEmpty(parts.BlobName))
                {
                    errors.Add($"{sectionPath}:ContainerUrl must be the URL of a container, e.g. https://<account>.blob.core.windows.net/recordings (a folder in it is Recording:Store:Prefix); it is '{Masked(ContainerUrl!)}'.");
                    urlContainer = null;
                }
                else if (!IsContainerName(urlContainer))
                {
                    errors.Add($"{sectionPath}:ContainerUrl names the container '{urlContainer}', which is not a container's name: 3 to 63 lowercase letters, digits and single hyphens, starting and ending with a letter or a digit.");
                }
                else if (!hasConnectionString && !HasSas(url) && url.Scheme != Uri.UriSchemeHttps)
                {
                    errors.Add($"{sectionPath}:ContainerUrl must use https with DefaultAzureCredential, which sends its token only over https; an http URL needs a SAS in its query or a {sectionPath}:ConnectionString. It is '{Masked(ContainerUrl!)}'.");
                }
            }
        }

        var container = string.IsNullOrWhiteSpace(Container) ? null : Container.Trim();
        if (container is not null && !IsContainerName(container))
        {
            errors.Add($"{sectionPath}:Container '{container}' is not a container's name: 3 to 63 lowercase letters, digits and single hyphens, starting and ending with a letter or a digit.");
        }
        else if (container is not null && urlContainer is not null && !string.Equals(container, urlContainer, StringComparison.Ordinal))
        {
            errors.Add($"{sectionPath}:Container '{container}' is not the container '{urlContainer}' that {sectionPath}:ContainerUrl names; set one of the two.");
        }

        if (hasConnectionString && container is null && !hasUrl)
        {
            errors.Add($"{sectionPath}:Container (the container's name) is required with {sectionPath}:ConnectionString, unless {sectionPath}:ContainerUrl names the container.");
        }

        return errors;
    }

    // The URL with its query, which may hold a SAS, masked: https://<account>.blob.core.windows.net/recordings?***.
    public static string Masked(string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        var query = url.IndexOf('?', StringComparison.Ordinal);
        return query < 0 ? url : $"{url[..query]}?***";
    }

    // Whether the query of the URL has a SAS: its signature, sig.
    internal static bool HasSas(Uri url)
    {
        return url.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Any(parameter => string.Equals(parameter.Split('=')[0], "sig", StringComparison.OrdinalIgnoreCase));
    }

    // Whether a credential signs in: a ContainerUrl without a SAS, and no ConnectionString.
    internal bool SignsInWithCredential()
    {
        return string.IsNullOrWhiteSpace(ConnectionString) && TryParseUrl(out var url) && !HasSas(url);
    }

    internal static bool IsContainerName(string name)
    {
        return ContainerNamePattern().IsMatch(name);
    }

    // The container ConnectionString addresses: Container, else the one ContainerUrl names.
    internal string? ConnectionStringContainer()
    {
        if (!string.IsNullOrWhiteSpace(Container))
        {
            return Container.Trim();
        }

        return TryParseUrl(out var url) ? new BlobUriBuilder(url).BlobContainerName : null;
    }

    internal bool TryParseUrl([NotNullWhen(true)] out Uri? url)
    {
        url = null;
        return !string.IsNullOrWhiteSpace(ContainerUrl) && Uri.TryCreate(ContainerUrl.Trim(), UriKind.Absolute, out url);
    }

    // Azure's rules: 3 to 63 characters, lowercase letters, digits and hyphens, no two hyphens in a row, a letter or a
    // digit at both ends.
    [GeneratedRegex(@"^(?=.{3,63}\z)[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerNamePattern();
}
