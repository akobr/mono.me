namespace _42.Crumble;

/// <summary>
/// What the polling of a volume of files remembers. The times of a file say nothing about when it came into the volume, so
/// there is a record of each file.
/// </summary>
/// <param name="Parts">
/// The folders that were listed completely, with everything below them. A file there that is not in <paramref name="Files"/>
/// is new. <see langword="null"/> before the first start.
/// </param>
/// <param name="Unlisted">
/// The folders in these parts that nobody could read when their files would have counted as old. They still count as old
/// when somebody can. For a folder below both a part and such a folder, the longer path counts.
/// </param>
/// <param name="Files">The <see cref="KnownFiles"/>, as one block: numbers would take twice the space in JSON.</param>
/// <param name="WasEmpty">
/// Whether the last sweep found nothing at all in the volume. The files are still known, because it can be a disk that is
/// not mounted. But one that comes back with another time or length counts as new.
/// </param>
/// <param name="UnreadSinceEmpty">
/// The folders with known files that no sweep has read completely since the volume was empty. What
/// <paramref name="WasEmpty"/> says still holds for them.
/// </param>
[GenerateSerializer]
internal sealed record FileVolumeEventPoolingState(
    [property: Id(0)] string[]? Parts,
    [property: Id(1)] string[]? Unlisted = null,
    [property: Id(2)] byte[]? Files = null,
    [property: Id(3)] bool WasEmpty = false,
    [property: Id(4)] string[]? UnreadSinceEmpty = null)
{
    /// <summary>
    /// Whether an unknown file of the folder was there before somebody listened to it. The closest entry counts: a narrower
    /// filter can have listed a folder below an unlisted one.
    /// </summary>
    public bool IsOld(string folder) => GetClosest(Unlisted, folder) >= GetClosest(Parts, folder);

    /// <summary>Whether the folder is in a part, with everything below it.</summary>
    public bool IsListed(string folder) => GetClosest(Parts, folder) >= 0;

    /// <returns>The length of the longest path that has the folder below it, or -1.</returns>
    private static int GetClosest(string[]? paths, string folder)
    {
        return (paths ?? []).Where(path => folder.StartsWith(path, StringComparison.Ordinal)).Select(static path => path.Length).DefaultIfEmpty(-1).Max();
    }
}
