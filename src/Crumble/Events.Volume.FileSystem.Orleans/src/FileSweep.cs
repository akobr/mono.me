using Microsoft.Extensions.Logging;

namespace _42.Crumble;

/// <summary>
/// One walk over the folders of a volume, which compares each file with what is known. It lives only in memory: after an
/// interruption the next one begins at the front, and what is known starts nothing.
/// </summary>
/// <remarks><see cref="ReadPage"/> blocks its thread, so it runs on one of the pool, and never at the same time as another method.</remarks>
internal sealed class FileSweep
{
    private readonly VolumeFolder _volume;
    private readonly string _volumeKey;
    private readonly FileVolumeEventPoolingState _before;
    private readonly string[] _parts;
    private readonly VolumeCrumb[] _crumbs;
    private readonly TimeSpan _settlingTime;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly IEnumerator<FolderListing> _walk;
    private readonly KnownFiles _known;

    /// <summary>The folders that were listed, and the ones that these listings have.</summary>
    private readonly HashSet<string> _listed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _there = new(StringComparer.Ordinal);

    /// <summary>The folders that could not be read, and whose files have to count as old when somebody can read them.</summary>
    private readonly HashSet<string> _unread = new(StringComparer.Ordinal);

    /// <summary>The folders that lost a known file during their listing, in the first sweep since the volume was empty.</summary>
    private readonly HashSet<string> _lossy = new(StringComparer.Ordinal);

    /// <summary>Whether the known files are others than in the last state that this sweep has created.</summary>
    private bool _hasChanges;

    /// <summary>The files with names that no path can have: how many, and one of them.</summary>
    private (int Count, string? Example) _refused;

    /// <summary>The folder that is compared now, the next one of its files, and the names of the ones before.</summary>
    private FolderListing? _listing;
    private int _next;
    private bool _isOld;
    private bool _isBack;
    private HashSet<ulong> _names = [];

    /// <param name="volume">The folder of the volume.</param>
    /// <param name="volumeKey">The key of the volume, for the log.</param>
    /// <param name="before">What the sweeps before have left.</param>
    /// <param name="parts">The folders that this sweep is for.</param>
    /// <param name="crumbs">The crumbs of the volume.</param>
    /// <param name="settlingTime">How old a file must be to start a crumb.</param>
    /// <param name="clock">The clock of the silo.</param>
    /// <param name="logger">Gets what the sweep has to skip.</param>
    public FileSweep(
        VolumeFolder volume,
        string volumeKey,
        FileVolumeEventPoolingState before,
        string[] parts,
        VolumeCrumb[] crumbs,
        TimeSpan settlingTime,
        TimeProvider clock,
        ILogger logger)
    {
        _volume = volume;
        _volumeKey = volumeKey;
        _before = before;
        _parts = parts;
        _crumbs = crumbs;
        _settlingTime = settlingTime;
        _clock = clock;
        _logger = logger;
        _known = new KnownFiles(before.Files);
        _walk = volume.Walk(parts).GetEnumerator();
    }

    /// <summary>
    /// Gets a value indicating whether the sweep only forgets what is gone. It starts no crumb and remembers no file then.
    /// This is for a state that the storage does not take, maybe because it is too large.
    /// </summary>
    public bool OnlyForgets { get; init; }

    /// <summary>Gets a value indicating whether all folders were compared.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the volume has nothing at all, although this sweep or one before has seen something.
    /// The sweep ends here, because it can be a disk that is not mounted.
    /// </summary>
    public bool IsVolumeEmpty { get; private set; }

    /// <summary>Gets how many files were compared.</summary>
    public int Listed { get; private set; }

    /// <summary>Compares the next files and folders, as many as a page has.</summary>
    /// <returns>The files whose crumbs have to start. They become known only with <see cref="Remember"/>.</returns>
    /// <exception cref="IOException">The volume is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">The volume cannot be read.</exception>
    public List<FoundFile> ReadPage(int size)
    {
        var found = new List<FoundFile>();

        for (var count = 0; count < size && !IsComplete && !IsVolumeEmpty; count++)
        {
            if (_listing is null)
            {
                if (_walk.MoveNext())
                {
                    OpenFolder(_walk.Current);
                }
                else
                {
                    Complete();
                }
            }
            else if (_next < _listing.Files.Length)
            {
                if (Compare(_listing.Path, _listing.Files[_next++]) is { } file)
                {
                    found.Add(file);
                }
            }
            else
            {
                _hasChanges |= _known.Keep(_listing.Path, _names);
                _listing = null;
            }
        }

        return found;
    }

    /// <summary>Makes a file known, after its crumbs have started.</summary>
    public void Remember(FoundFile file)
    {
        _known.Set(file.Folder, KnownFiles.GetName(file.Name), file.Stamp);
        _hasChanges = true;
    }

    /// <summary>
    /// Creates the state in the middle of the sweep. A file that is not known there has to count as it did before, so only
    /// the files are new in it.
    /// </summary>
    public FileVolumeEventPoolingState CreateState()
    {
        _hasChanges = false;
        return _before with { Files = _known.ToBlock() };
    }

    /// <summary>Creates the state at the end of the sweep.</summary>
    /// <returns><see langword="null"/> when nothing has changed since the last one.</returns>
    public FileVolumeEventPoolingState? CreateLastState()
    {
        if (OnlyForgets)
        {
            return _hasChanges ? CreateState() : null;
        }

        string[] before = _before.Unlisted ?? [];
        string[] unlisted = [.. GetUnseen(before).Union(_unread).Order(StringComparer.Ordinal)];

        // the files of a folder that this sweep could not read, or that its crumbs do not need, are still not back
        var unseen = GetUnseen(_before.WasEmpty ? _known.Folders : _before.UnreadSinceEmpty ?? []);
        string[] unreadSinceEmpty = [.. unseen.Union(_lossy).Order(StringComparer.Ordinal)];

        // a part inside another one says something only when a folder between them is unlisted
        var all = (_before.Parts ?? []).Union(_parts);
        string[] parts = unlisted.Length > 0 ? [.. all.Order(StringComparer.Ordinal)] : all.WithoutCovered();

        var isSame = !_hasChanges
            && !_before.WasEmpty
            && unreadSinceEmpty.SequenceEqual(_before.UnreadSinceEmpty ?? [])
            && unlisted.SequenceEqual(before)
            && parts.SequenceEqual(_before.Parts ?? []);

        return isSame ? null : new FileVolumeEventPoolingState(parts, unlisted, _known.ToBlock(), UnreadSinceEmpty: unreadSinceEmpty);
    }

    /// <summary>Gets the folders that this sweep has neither read nor missed.</summary>
    private IEnumerable<string> GetUnseen(IEnumerable<string> folders) => folders.Where(folder => !IsRead(folder) && !IsGone(folder));

    private bool IsInPart(string folder) => _parts.Any(part => folder.StartsWith(part, StringComparison.Ordinal));

    private bool IsRead(string folder) => _listed.Contains(folder) && IsInPart(folder);

    /// <summary>Whether the folder, or one above it, was missing in the listing of the folder that should have it.</summary>
    private bool IsGone(string folder)
    {
        for (var start = 0; start < folder.Length;)
        {
            if (!_listed.Contains(folder[..start]))
            {
                return false;
            }

            start = folder.IndexOf('/', start) + 1;

            if (!_there.Contains(folder[..start]))
            {
                return true;
            }
        }

        return false;
    }

    private void OpenFolder(FolderListing listing)
    {
        if (listing.Problem is not null)
        {
            // the whole disk can be away, and that is one warning and not one for each folder that is left
            IsVolumeEmpty = !_volume.HasContent();

            if (IsVolumeEmpty || listing.IsGone)
            {
                // when only this folder is gone, somebody has deleted it a moment ago, which the next sweep sees
                return;
            }

            _logger.LogWarning(listing.Problem, "The folder '{Folder}' of the volume '{VolumeKey}' cannot be read. What is known of its files stays as it is.", listing.Path, _volumeKey);

            // it can be above the parts, and then nobody can reach them
            var unread = IsInPart(listing.Path) ? [listing.Path] : _parts.Where(part => part.StartsWith(listing.Path, StringComparison.Ordinal));
            _unread.UnionWith(unread.Where(_before.IsOld));
            return;
        }

        if (listing is { Path: "", IsEmpty: true } && (listing.IsEmptied || _before.WasEmpty || _known.Folders.Count > 0 || _before.Unlisted is { Length: > 0 }))
        {
            IsVolumeEmpty = true;
            return;
        }

        _listed.Add(listing.Path);
        _there.UnionWith(listing.Folders);

        if (listing.Refused.Length > 0)
        {
            _refused = (_refused.Count + listing.Refused.Length, _refused.Example ?? listing.Refused[0]);
        }

        if (IsInPart(listing.Path))
        {
            _listing = listing;
            _next = 0;
            _isOld = _before.IsOld(listing.Path);
            _isBack = _before.WasEmpty || _before.UnreadSinceEmpty?.Contains(listing.Path) == true;

            // A file that was gone during the listing can be one of a disk that was away for a moment. When somebody has
            // deleted it, the next listing does not have it at all.
            _names = [.. listing.Lost.Select(KnownFiles.GetName)];

            if (_isBack && _names.Any(name => _known.Find(listing.Path, name) is not null))
            {
                // when it comes back with another time or length, it still has to be new
                _lossy.Add(listing.Path);
            }
        }
    }

    private FoundFile? Compare(string folder, FileEntry file)
    {
        var name = KnownFiles.GetName(file.Name);
        var known = _known.Find(folder, name);
        var stamp = KnownFiles.GetStamp(file.LastWriteTimeUtc, file.Length);
        _names.Add(name);
        Listed++;

        if (known == stamp || OnlyForgets)
        {
            return null;
        }

        var isNew = known is null ? !_isOld : _isBack;
        var path = folder + file.Name;
        var crumbs = isNew || known is not null
            ? Array.FindAll(_crumbs, crumb => (isNew || crumb.Event.IsSingleAndSynchronized) && crumb.Matches(path))
            : [];

        if (crumbs.Length == 0)
        {
            _known.Set(folder, name, stamp);
            _hasChanges = true;
            return null;
        }

        var present = GetSettledStamp(path);

        if (present is null && isNew)
        {
            // it waits, and it has to be new in the next sweep too: after an empty volume it would only be a changed one
            _names.Remove(name);
        }

        return present is null || present == known ? null : new FoundFile(folder, file.Name, present.Value, crumbs);
    }

    /// <summary>Looks at the file itself, because the listing of NTFS has old values of a file that is open.</summary>
    /// <returns><see langword="null"/> when its crumbs cannot start now.</returns>
    private ulong? GetSettledStamp(string path)
    {
        try
        {
            var file = _volume.GetListedFile(path);
            var time = VolumeFolder.GetLastWriteTime(file);
            var age = _clock.GetUtcNow().UtcDateTime - time;
            var stamp = KnownFiles.GetStamp(time, file.Length);

            // A clock can be a little off. But a time that is further in the future was set by somebody, like a copy that keeps
            // the times, and this happens when the content is complete.
            if (age.Duration() < _settlingTime)
            {
                return null;
            }

            _volume.Open(file).Dispose();
            return stamp;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // one warning when the whole volume cannot be read any more, and not one for each of its files
            _volume.CheckContent();
            _logger.LogWarning(exception, "The file '{Path}' of the volume '{VolumeKey}' cannot be opened. Its crumbs start in the first sweep that can open it.", path, _volumeKey);
            return null;
        }
    }

    private void Complete()
    {
        foreach (var folder in _known.Folders.Where(IsGone).ToArray())
        {
            _hasChanges |= _known.Keep(folder, new HashSet<ulong>());
        }

        if (_refused.Count > 0)
        {
            _logger.LogWarning(
                "The volume '{VolumeKey}' has {Count} files or folders with names that no path can have, such as '{Path}'. They start no crumb.",
                _volumeKey,
                _refused.Count,
                _refused.Example);
        }

        IsComplete = true;
    }
}
