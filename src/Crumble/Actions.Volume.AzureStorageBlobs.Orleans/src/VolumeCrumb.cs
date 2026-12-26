namespace _42.Crumble;

/// <summary>
/// A crumb of a volume. It has the filters of all its triggers for the volume, so that it starts once for an entity that
/// matches several of them.
/// </summary>
/// <param name="Trigger">One of the triggers. They differ only in their filters.</param>
internal sealed record VolumeCrumb(ActionModel<VolumeActionAttribute, string> Trigger, VolumeFilter[] Filters)
{
    public bool Matches(string path) => Filters.Any(filter => filter.Matches(path));
}
