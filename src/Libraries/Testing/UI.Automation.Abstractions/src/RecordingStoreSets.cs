namespace _42.Testing.UI.Automation;

// The recording sets of a store, written and listed alike by every publisher and source of a store: the set of a case
// is the files <folder>/<base name><suffix> (RecordingSetName, RecordingSetFiles), the folder being the case's id, e.g.
// SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm.
public static class RecordingStoreSets
{
    // Writes a set into the folder: the artifacts of RecordingSetFiles (by artifact name, the first of a name), in its
    // order, the video last. A set whose video the folder has is not written again (AlreadyStored); one without its video
    // is completed: a file of the set that the folder has, or that appears meanwhile (a conflict of the store), is kept
    // as it is, never overwritten. open gives an artifact's content, or null when its file is missing (the file is left
    // out); each stream is disposed after its write. A failure stops the set: Error names the file and why, and Files
    // has the files of the set before it. Throws ArgumentException for a base name that is not one of a set
    // (RecordingSetName.Create) or a folder that is not a path of a store, and OperationCanceledException on
    // cancellation.
    public static async Task<RecordingSetWrite> WriteAsync(
        IRecordingStore store,
        string folder,
        string baseName,
        IReadOnlyList<TestArtifact> artifacts,
        Func<TestArtifact, Stream?> open,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(open);
        CheckFolder(folder);
        ArgumentNullException.ThrowIfNull(baseName);
        if (!RecordingSetName.TryParse(baseName, out var name) || name.Suffix.Length > 0)
        {
            throw new ArgumentException($"'{baseName}' is not the base name of a recording set, case-<id>-<yyyyMMdd>-<commit> (RecordingSetName.Create).", nameof(baseName));
        }

        var files = new List<string>();
        var current = baseName;
        try
        {
            var existing = (await store.ListAsync(RecordingStorePaths.Combine(folder, $"{baseName}."), cancellationToken))
                .Select(file => file.Path)
                .ToHashSet(StringComparer.Ordinal);
            if (existing.Contains(RecordingStorePaths.Combine(folder, baseName + RecordingSetFiles.Video.Suffix)))
            {
                var stored = RecordingSetFiles.All
                    .Select(kind => RecordingStorePaths.Combine(folder, baseName + kind.Suffix))
                    .Where(existing.Contains)
                    .ToArray();
                return new RecordingSetWrite(baseName, stored, AlreadyStored: true);
            }

            foreach (var kind in RecordingSetFiles.All)
            {
                if (artifacts.FirstOrDefault(artifact => string.Equals(artifact.Name, kind.Artifact, StringComparison.Ordinal)) is not { } artifact)
                {
                    continue;
                }

                var path = RecordingStorePaths.Combine(folder, baseName + kind.Suffix);
                current = baseName + kind.Suffix;
                if (existing.Contains(path))
                {
                    files.Add(path);
                    continue;
                }

                var content = open(artifact);
                if (content is null)
                {
                    continue;
                }

                await using (content)
                {
                    try
                    {
                        await store.PutAsync(path, content, artifact.MimeType, cancellationToken);
                    }
                    catch (RecordingStoreConflictException)
                    {
                        // Written meanwhile, e.g. by a run of the same commit: the store keeps it as it is.
                    }
                }

                files.Add(path);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new RecordingSetWrite(baseName, files, AlreadyStored: false, Error: $"{current}: {exception.Message}");
        }

        return new RecordingSetWrite(baseName, files, AlreadyStored: false);
    }

    // The sets of a case in the folder, newest first (RecordingSet.Group: by day, then by their newest file); each file's
    // Locator is its path in the store.
    public static async Task<IReadOnlyList<RecordingSet>> ListAsync(
        IRecordingStore store,
        string system,
        string folder,
        string caseId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(caseId);
        CheckFolder(folder);

        var stored = await store.ListAsync(RecordingStorePaths.Combine(folder, RecordingSetName.CasePrefix(caseId)), cancellationToken);
        var files = stored
            .Where(file => string.Equals(file.Path, RecordingStorePaths.Combine(folder, RecordingStorePaths.NameOf(file.Path)), StringComparison.Ordinal))
            .OrderByDescending(file => file.LastModified)
            .Select(file => RecordingSetFile.FromName(RecordingStorePaths.NameOf(file.Path), file.Size, file.Path))
            .OfType<RecordingSetFile>();
        return RecordingSet.Group(system, caseId, files);
    }

    // An empty folder is the store's root.
    private static void CheckFolder(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var trimmed = folder.TrimEnd(RecordingStorePaths.Separator);
        if (trimmed.Length > 0)
        {
            RecordingStorePaths.CheckPath(trimmed, nameof(folder));
        }
    }
}
