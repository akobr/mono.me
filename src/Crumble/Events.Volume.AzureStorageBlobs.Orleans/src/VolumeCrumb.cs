namespace _42.Crumble;

/// <summary>
/// A crumb of a volume. It has the filters of all its events for the volume, so that it starts once for an entity that
/// matches several of them.
/// </summary>
/// <param name="Event">One of the events. They differ only in their filters.</param>
internal sealed record VolumeCrumb(EventModel<VolumeEventAttribute, string> Event, VolumeFilter[] Filters)
{
    public bool Matches(string path) => Filters.Any(filter => filter.Matches(path));
}
