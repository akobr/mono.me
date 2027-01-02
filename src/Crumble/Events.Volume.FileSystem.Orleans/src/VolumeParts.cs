namespace _42.Crumble;

/// <summary>The parts of a volume: the folders that filters need, each with everything below it.</summary>
internal static class VolumeParts
{
    /// <summary>
    /// Gets the folders that have all files of the crumbs. The filter <c>in/invoice-*</c> needs all of <c>in/</c>, because
    /// only a whole folder shows which of its files are gone.
    /// </summary>
    public static string[] GetParts(this IEnumerable<VolumeCrumb> crumbs)
    {
        return crumbs.GetPrefixes().Select(static prefix => prefix[..(prefix.LastIndexOf('/') + 1)]).WithoutCovered();
    }
}
