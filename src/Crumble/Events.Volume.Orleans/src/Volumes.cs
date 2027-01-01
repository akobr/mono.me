namespace _42.Crumble;

/// <summary>The volumes that crumbs listen to.</summary>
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

    /// <summary>The prefixes that a listing needs to find all entities of the crumbs, each entity below one of them only.</summary>
    public static string[] GetPrefixes(this IEnumerable<VolumeCrumb> crumbs)
    {
        return crumbs.SelectMany(static crumb => crumb.Filters).Select(static filter => filter.Prefix).WithoutCovered();
    }

    /// <summary>Leaves out each prefix that another one covers.</summary>
    public static string[] WithoutCovered(this IEnumerable<string> prefixes)
    {
        var all = prefixes.Distinct().ToArray();

        return
        [
            .. all
                .Where(prefix => !all.Any(other => other != prefix && prefix.StartsWith(other, StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal),
        ];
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
