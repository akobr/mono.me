namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>
/// What a sweep has to do, in the shortest way to write it down: with whole paths, one list of files, and all at once. The
/// polling has hashes, folders, pages and interruptions instead, and has to come to the same result.
/// </summary>
internal sealed class VolumeModel
{
    private readonly Dictionary<string, (DateTime Time, long Length)> _known = [];
    private readonly HashSet<string> _listed = [];
    private HashSet<string> _unlisted = [];
    private HashSet<string> _unreadSinceEmpty = [];

    public int KnownCount => _known.Count;

    public IEnumerable<string> Unlisted => _unlisted.Order(StringComparer.Ordinal);

    public bool WasEmpty { get; private set; }

    public IEnumerable<string> UnreadSinceEmpty => _unreadSinceEmpty.Order(StringComparer.Ordinal);

    /// <returns>The crumbs that have to start, each as "crumb path".</returns>
    public List<string> Sweep(TestPolling polling, HashSet<string> denied, EventModel<VolumeEventAttribute, string>[] events)
    {
        var started = new List<string>();
        var root = polling.Folder.Root;
        var folders = polling.Folder.Directory.GetDirectories(root, "*", SearchOption.AllDirectories).Select(path => GetName(path) + "/").Append(string.Empty).ToHashSet();
        var files = polling.Folder.Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(GetName, path => polling.Folder.GetFile(path));
        var wanted = events.Select(static model => GetFolder(new VolumeFilter(model.Event.PathFilter).Prefix)).ToHashSet();
        var parts = wanted.Where(part => !wanted.Any(other => other != part && part.StartsWith(other, StringComparison.Ordinal))).ToHashSet();

        if (denied.Contains(string.Empty))
        {
            return started;
        }

        if (files.Count == 0 && folders.Count == 1 && (_known.Count > 0 || _unlisted.Count > 0))
        {
            WasEmpty = true;
            return started;
        }

        if (WasEmpty)
        {
            _unreadSinceEmpty = [.. _known.Keys.Select(GetFolder)];
        }

        foreach (var (path, file) in files.Where(file => IsInPart(GetFolder(file.Key)) && IsReadable(GetFolder(file.Key))))
        {
            var stamp = (file.LastWriteTime.UtcDateTime, (long)file.Contents.Length);
            var isKnown = _known.TryGetValue(path, out var known);

            if (isKnown && known == stamp)
            {
                continue;
            }

            var isNew = isKnown ? _unreadSinceEmpty.Contains(GetFolder(path)) : !IsOld(GetFolder(path));
            var crumbs = events
                .Where(model => (isNew || (isKnown && model.IsSingleAndSynchronized)) && new VolumeFilter(model.Event.PathFilter).Matches(path))
                .Select(model => $"{model.CrumbKey} {path}")
                .Distinct()
                .ToArray();
            var waits = (polling.Clock.GetUtcNow() - file.LastWriteTime).Duration() < polling.Settings.SettlingTime || file.AllowedFileShare == FileShare.None;

            if (crumbs.Length == 0 || !waits)
            {
                started.AddRange(crumbs);
                _known[path] = stamp;
            }
            else if (isNew)
            {
                _known.Remove(path);
            }
        }

        foreach (var path in _known.Keys.Where(path => !files.ContainsKey(path)).ToArray())
        {
            if (IsGone(GetFolder(path)) || (IsInPart(GetFolder(path)) && IsReadable(GetFolder(path))))
            {
                _known.Remove(path);
            }
        }

        // the highest folders that cannot be read, or the parts below them
        var unread = folders
            .Where(folder => denied.Contains(folder) && GetAbove(folder).SkipLast(1).All(above => !denied.Contains(above)))
            .SelectMany(folder => IsInPart(folder) ? [folder] : parts.Where(part => part.StartsWith(folder, StringComparison.Ordinal)))
            .Where(IsOld)
            .ToArray();

        _unlisted = [.. _unlisted.Where(IsUnseen), .. unread];
        _unreadSinceEmpty = [.. _unreadSinceEmpty.Where(IsUnseen)];
        _listed.UnionWith(parts);
        WasEmpty = false;
        return started;

        string GetName(string path) => polling.Folder.Path.GetRelativePath(root, path).Replace('\\', '/');

        bool IsInPart(string folder) => parts.Any(part => folder.StartsWith(part, StringComparison.Ordinal));

        bool IsReadable(string folder) => folders.Contains(folder) && GetAbove(folder).All(above => !denied.Contains(above));

        bool IsUnseen(string folder) => !IsGone(folder) && !(IsInPart(folder) && IsReadable(folder));

        // only when the closest folder that is there was listed, which needs a part below it or above it
        bool IsGone(string folder)
        {
            if (folders.Contains(folder))
            {
                return false;
            }

            var closest = GetAbove(folder).Last(folders.Contains);
            return IsReadable(closest) && (IsInPart(closest) || parts.Any(part => part.StartsWith(closest, StringComparison.Ordinal)));
        }
    }

    private static string GetFolder(string path) => path[..(path.LastIndexOf('/') + 1)];

    /// <summary>The folder of the volume, all folders on the way, and the folder itself.</summary>
    private static IEnumerable<string> GetAbove(string folder)
    {
        return folder.Select((letter, index) => letter == '/' ? folder[..(index + 1)] : null).OfType<string>().Prepend(string.Empty);
    }

    private bool IsOld(string folder)
    {
        var closest = GetAbove(folder).LastOrDefault(above => _listed.Contains(above) || _unlisted.Contains(above));
        return closest is null || _unlisted.Contains(closest);
    }
}
