namespace _42.Crumble;

/// <summary>The volumes that crumbs listen to, and their names in Azure Storage.</summary>
internal static class Volumes
{
    /// <summary>The crumbs of each volume, by its key.</summary>
    /// <exception cref="InvalidOperationException">The filter of an event cannot match any entity.</exception>
    public static ILookup<string, VolumeCrumb> GetVolumes(this IEventRegistry registry)
    {
        return registry
            .GetEvents<VolumeEventAttribute, string>()
            .GroupBy(static model => (VolumeKey: model.Event.VolumeKey ?? VolumeKeys.Default, model.CrumbKey))
            .ToLookup(
                static events => events.Key.VolumeKey,
                static events => new VolumeCrumb(events.First(), [.. events.Select(CreateFilter)]));
    }

    /// <summary>The crumbs of each volume, for the start of a host, which must not go on with a volume that cannot be.</summary>
    /// <exception cref="InvalidOperationException">
    /// The filter of an event cannot match any entity, or the key of a volume cannot be the name of a container.
    /// </exception>
    public static ILookup<string, VolumeCrumb> GetCheckedVolumes(this IEventRegistry registry)
    {
        var volumes = registry.GetVolumes();

        foreach (var volume in volumes)
        {
            ThrowIfNotContainerName(volume.Key, volume.First().Event.CrumbKey);
        }

        return volumes;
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

    private static void ThrowIfNotContainerName(string volumeKey, string crumbKey)
    {
        if (!BlobStorage.IsContainerName(volumeKey))
        {
            throw new InvalidOperationException(
                $"The crumb '{crumbKey}' listens to the volume '{volumeKey}', which cannot be the name of an Azure Storage container: "
                + $"{BlobStorage.ContainerNameRule}.");
        }
    }

    private static VolumeFilter CreateFilter(EventModel<VolumeEventAttribute, string> model)
    {
        try
        {
            return new VolumeFilter(model.Event.PathFilter);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException($"The volume event of the crumb '{model.CrumbKey}' cannot be used. {exception.Message}", exception);
        }
    }
}
