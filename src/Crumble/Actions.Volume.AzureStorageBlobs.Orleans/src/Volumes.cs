using System.Text.RegularExpressions;

namespace _42.Crumble;

/// <summary>The volumes that crumbs listen to, and their names in Azure Storage.</summary>
internal static partial class Volumes
{
    /// <summary>The volume of a <see cref="VolumeActionAttribute"/> that names none.</summary>
    public const string DefaultKey = "default";

    /// <summary>The crumbs of each volume, by its key.</summary>
    /// <exception cref="InvalidOperationException">The filter of a trigger cannot match any entity.</exception>
    public static ILookup<string, VolumeCrumb> GetVolumes(this IActionRegistry registry)
    {
        return registry
            .GetActions<VolumeActionAttribute, string>()
            .GroupBy(static trigger => (VolumeKey: trigger.Action.VolumeKey ?? DefaultKey, trigger.CrumbKey))
            .ToLookup(
                static triggers => triggers.Key.VolumeKey,
                static triggers => new VolumeCrumb(triggers.First(), [.. triggers.Select(CreateFilter)]));
    }

    /// <summary>The prefixes that a listing needs to find all entities of the crumbs, each entity below one of them only.</summary>
    public static string[] GetPrefixes(this IEnumerable<VolumeCrumb> crumbs)
    {
        var prefixes = crumbs.SelectMany(static crumb => crumb.Filters).Select(static filter => filter.Prefix).Distinct().ToArray();

        return
        [
            .. prefixes
                .Where(prefix => !prefixes.Any(other => other != prefix && prefix.StartsWith(other, StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal),
        ];
    }

    public static void ThrowIfNotContainerName(string volumeKey, string crumbKey)
    {
        if (volumeKey.Length is < 3 or > 63 || !ContainerName().IsMatch(volumeKey))
        {
            throw new InvalidOperationException(
                $"The crumb '{crumbKey}' listens to the volume '{volumeKey}', which cannot be the name of an Azure Storage container: "
                + "it needs 3 to 63 lower-case letters, digits and single hyphens between them.");
        }
    }

    private static VolumeFilter CreateFilter(ActionModel<VolumeActionAttribute, string> trigger)
    {
        try
        {
            return new VolumeFilter(trigger.Action.PathFilter);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException($"The volume trigger of the crumb '{trigger.CrumbKey}' cannot be used. {exception.Message}", exception);
        }
    }

    // the names with a dollar sign are containers that Azure has a use for
    [GeneratedRegex(@"\A(\$root|\$web|[a-z0-9]+(-[a-z0-9]+)*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();
}
