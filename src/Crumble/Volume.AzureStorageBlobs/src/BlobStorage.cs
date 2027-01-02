using System.Text.RegularExpressions;

namespace _42.Crumble;

/// <summary>What the volumes in Azure Blob Storage and the polling of their events have to know about it.</summary>
public static partial class BlobStorage
{
    /// <summary>
    /// The name of the store in the <see cref="VolumeMap"/>, in messages, and of the options that only its volumes have.
    /// </summary>
    public const string StoreName = "Azure Blob Storage";

    /// <summary>What the name of a container needs, for a message.</summary>
    internal const string ContainerNameRule = "it needs 3 to 63 lower-case letters, digits and single hyphens between them";

    internal static bool IsContainerName(string volumeKey)
    {
        return volumeKey.Length is >= 3 and <= 63 && ContainerName().IsMatch(volumeKey);
    }

    /// <summary>An account with a hierarchical namespace has an empty blob with this mark for each folder.</summary>
    internal static bool IsFolder(IDictionary<string, string>? metadata)
    {
        return metadata?.Any(static entry => string.Equals(entry.Key, "hdi_isfolder", StringComparison.OrdinalIgnoreCase) && bool.TryParse(entry.Value, out var value) && value) == true;
    }

    // the names with a dollar sign are containers that Azure has a use for
    [GeneratedRegex(@"\A(\$root|\$web|[a-z0-9]+(-[a-z0-9]+)*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();
}
