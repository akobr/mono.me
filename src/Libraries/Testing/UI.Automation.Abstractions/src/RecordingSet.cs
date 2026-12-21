namespace _42.Testing.UI.Automation;

// A recording set of a case as a source lists it: the system, the case, the base name, the day and the short commit of
// its name, its files in the order of RecordingSetFiles, and the variant of the test ($name) for a set of one. Complete
// when its video is there: a publisher writes the video last, and a terminal recording renders one too. Variants that
// share a case have a set each.
public sealed record RecordingSet(string System, string CaseId, string BaseName, DateOnly Date, string Commit, IReadOnlyList<RecordingSetFile> Files, bool Complete, string? Variant = null)
{
    // The file of the kind, e.g. RecordingSetFiles.Timeline; null when the set lacks it.
    public RecordingSetFile? Find(RecordingSetFileKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return Files.FirstOrDefault(file => string.Equals(file.Suffix, kind.Suffix, StringComparison.OrdinalIgnoreCase));
    }

    // The sets of one case among the files a source found, newest first: by day, and within a day in the order of the
    // files (so give them newest first). A file whose name is not one of a set, or of another case, is left out; the
    // case id is compared without regard to case. The files of a set are in the order of RecordingSetFiles, any other
    // suffix after them by name.
    public static IReadOnlyList<RecordingSet> Group(string system, string caseId, IEnumerable<RecordingSetFile> files)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(caseId);
        ArgumentNullException.ThrowIfNull(files);

        var id = caseId.Trim();
        var sets = new List<(RecordingSetName Name, List<RecordingSetFile> Files)>();
        foreach (var file in files)
        {
            if (!RecordingSetName.TryParse(file.Name, out var name) || name.Suffix.Length == 0 || !string.Equals(name.CaseId, id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The suffix as the name has it.
            var named = string.Equals(file.Suffix, name.Suffix, StringComparison.Ordinal) ? file : file with { Suffix = name.Suffix };
            var index = sets.FindIndex(set => string.Equals(set.Name.BaseName, name.BaseName, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                sets.Add((name, [named]));
            }
            else
            {
                sets[index].Files.Add(named);
            }
        }

        return sets
            .OrderByDescending(set => set.Name.Date)
            .Select(set =>
            {
                var ordered = set.Files
                    .OrderBy(file => RecordingSetFiles.ForSuffix(file.Suffix) is { } kind ? Order(kind) : RecordingSetFiles.All.Count)
                    .ThenBy(file => file.Name, StringComparer.Ordinal)
                    .ToArray();
                var complete = ordered.Any(file => string.Equals(file.Suffix, RecordingSetFiles.Video.Suffix, StringComparison.OrdinalIgnoreCase));
                return new RecordingSet(system, set.Name.CaseId, set.Name.BaseName, set.Name.Date, set.Name.Commit, ordered, complete, set.Name.Variant);
            })
            .ToArray();
    }

    private static int Order(RecordingSetFileKind kind)
    {
        for (var index = 0; index < RecordingSetFiles.All.Count; index++)
        {
            if (ReferenceEquals(RecordingSetFiles.All[index], kind))
            {
                return index;
            }
        }

        return RecordingSetFiles.All.Count;
    }
}
