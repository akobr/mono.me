using System.IO.Abstractions;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Reporting;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The output diff of a run (Head: its commit): each test that passed against its base, by the rules of the recording
// player (OutputModelDiff). RunAsync reads it from the variables of the run's tool (the suites' OutputDiffUpdate) and
// writes output-diff.json (schema 42.ui-automation.output-diff.v1) and output-diff.md (OutputDiffMarkdown) into
// OUTPUT_DIFF_OUTPUT.
//
// The head: every output.json below OUTPUT_DIFF_ARTIFACTS, found by its name (the paths in results.jsonl may be a
// container's); of the attempts of one test id and layout the highest that passed. A test that did not pass is left out,
// because it has no published set, and counted (LeftOut).
//
// The base of a test, a variant and a case (a link of the test for the case system, in its canonical id) is the newest
// complete set of the case system's recordings
// - of the same variant (a set without a variant is not the base of a variant);
// - whose commit is not the head's own and not "local";
// - that has an output model, whose layout is the head's;
// - whose commit is in the history of OUTPUT_DIFF_SINCE (the commit where the branch starts), or of the head without it
//   (ICommitAncestry), so a pull request's own first recording is not the base of its second.
// Without a known ancestor it is the newest set of unknown ancestry, with a note; a known ancestor has a note when newer
// sets of unknown ancestry were passed over, because one of them may be the right base (PassedOverNote). Without any set
// the test is new, and when the case has sets but none qualifies, new with a note. The conditions that need no file come
// first, so the output models of few sets are downloaded. With OUTPUT_DIFF_BASE, an artifacts folder of another run is the base: a
// test pairs by its id and layout, its case is its first link, and no case system, commit or network is used.
//
// The timeline.json and the input.json next to an output model (of a set, its files of these kinds) make the comparison
// more exact: which step is which, and which texts are placeholders. Only those of a base that is compared are downloaded.
// The test is compared without one that is missing or cannot be read; the latter has a note, and so has a test whose
// steps are paired by their numbers for want of a timeline (OutputDiff.PairingNote).
//
// What cannot be read is a note of its test (Unread): the recordings of its case, a base's output model (in a base
// folder, a file of the test's own <Class>/<Test> folder), or the head's own file, which is then named by its folder.
public sealed record OutputDiffReport(string Head, IReadOnlyList<OutputDiffEntry> Tests)
{
    public const string SchemaName = "42.ui-automation.output-diff.v1";

    public const string JsonFileName = "output-diff.json";

    public const string MarkdownFileName = "output-diff.md";

    // The artifacts folder of the run.
    public const string ArtifactsVariable = "OUTPUT_DIFF_ARTIFACTS";

    // The commit of the run.
    public const string HeadVariable = "OUTPUT_DIFF_HEAD";

    // The folder for output-diff.json and output-diff.md.
    public const string OutputVariable = "OUTPUT_DIFF_OUTPUT";

    // Optional: the commit where the branch starts; the head when missing or empty.
    public const string SinceVariable = "OUTPUT_DIFF_SINCE";

    // Optional: an artifacts folder of another run as the base.
    public const string BaseVariable = "OUTPUT_DIFF_BASE";

    public const string UnknownAncestryNote = "the base is not known to be on this branch's history";

    public const string NoBaseNote = "the case has recordings, but none is a base for this run";

    // The commit of a set recorded without one (TestScope.PublishRecordingAsync).
    private const string LocalCommit = "local";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The outputs without a comparison because no attempt of their test passed, one per test, variant and layout.
    public int LeftOut { get; init; }

    // Reads the variables, compares, and writes output-diff.json and output-diff.md. What cannot be read is a note of its
    // test. Throws only for a missing OUTPUT_DIFF_ARTIFACTS, OUTPUT_DIFF_HEAD or OUTPUT_DIFF_OUTPUT (an
    // InvalidOperationException that names it). caseSystem is asked only without OUTPUT_DIFF_BASE, once.
    public static async Task<OutputDiffReport> RunAsync(
        IFileSystem fileSystem,
        Func<CaseSystem> caseSystem,
        ICommitAncestry ancestry,
        Func<string, string?> variable,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(caseSystem);
        ArgumentNullException.ThrowIfNull(ancestry);
        ArgumentNullException.ThrowIfNull(variable);

        var artifacts = Required(variable, ArtifactsVariable, "the artifacts folder of the run");
        var head = Required(variable, HeadVariable, "the commit of the run");
        var output = Required(variable, OutputVariable, "the folder for output-diff.json and output-diff.md");
        var since = Optional(variable, SinceVariable) ?? head;
        var baseFolder = Optional(variable, BaseVariable);

        var entries = new List<OutputDiffEntry>();
        var attempts = ReadHeads(fileSystem, artifacts, entries);
        var heads = Latest(attempts).Select(attempt => WithFiles(fileSystem, artifacts, attempt)).ToList();
        if (baseFolder is not null)
        {
            CompareWithFolder(fileSystem, baseFolder, heads, entries);
        }
        else
        {
            await CompareWithRecordingsAsync(caseSystem, ancestry, head, since, heads, entries, cancellationToken);
        }

        var report = new OutputDiffReport(head.Trim(), Sorted(entries)) { LeftOut = attempts.Select(KeyOf).Distinct().Count() - heads.Count };
        report.Write(fileSystem, output);
        return report;
    }

    // output-diff.json: the schema, the head, the number of outputs left out, and per test its status, the number of its
    // differences that count (null without a base), its base, the two recordings as a link of the player names them, and
    // its note.
    public string ToJson()
    {
        var tests = new JsonArray();
        foreach (var entry in Tests)
        {
            tests.Add(new JsonObject
            {
                ["test"] = entry.Test,
                ["variant"] = entry.Variant,
                ["case"] = entry.Case,
                ["layout"] = entry.Layout,
                ["status"] = JsonNamingPolicy.CamelCase.ConvertName(entry.Status.ToString()),
                ["changes"] = entry.Diff?.Count,
                ["base"] = entry.Base,
                ["older"] = entry.Older,
                ["newer"] = entry.Newer,
                ["note"] = entry.Note,
            });
        }

        var root = new JsonObject { ["schema"] = SchemaName, ["head"] = Head, ["leftOut"] = LeftOut, ["tests"] = tests };
        return root.ToJsonString(WriteOptions).ReplaceLineEndings("\n") + "\n";
    }

    // Writes output-diff.json and output-diff.md into the directory, UTF-8 without a byte order mark; creates it.
    public void Write(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        fileSystem.Directory.CreateDirectory(directory);
        fileSystem.File.WriteAllText(fileSystem.Path.Combine(directory, JsonFileName), ToJson(), Utf8);
        fileSystem.File.WriteAllText(fileSystem.Path.Combine(directory, MarkdownFileName), OutputDiffMarkdown.Render(this), Utf8);
    }

    // "<Class>.<Method>" of a test, as RecordingSelection.NameOf names it: the class's name without its namespace.
    internal static string NameOf(ModelTest test)
    {
        return $"{test.Class[(test.Class.LastIndexOf('.') + 1)..]}.{test.Method}";
    }

    // The note of a base that is a known ancestor, when count newer sets of unknown ancestry were passed over, the newest
    // of them the set newest (its base name): the base may be older than it should be.
    internal static string PassedOverNote(string newest, int count)
    {
        return count == 1
            ? $"the newer set {newest} was passed over: its commit is not known to be on this branch's history"
            : $"{count} newer sets were passed over, the newest {newest}: their commits are not known to be on this branch's history";
    }

    // The name of a published set without its case, by which a link of the player names it in the case it is about:
    // 20261225-e9d67c1-maximum_raised of case-105-20261225-e9d67c1-maximum_raised. Null for no name of a set.
    internal static string? KeyOf(string? baseName)
    {
        return RecordingSetName.TryParse(baseName, out var name) ? name.BaseName[RecordingSetName.CasePrefix(name.CaseId).Length..] : null;
    }

    private static string Required(Func<string, string?> variable, string name, string meaning)
    {
        return Optional(variable, name) ?? throw new InvalidOperationException($"{name} is not set: it is {meaning}.");
    }

    private static string? Optional(Func<string, string?> variable, string name)
    {
        var value = variable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    // The head's output models; a file that cannot be read is an Unread entry named by its folder, and a folder that
    // cannot be walked one named ".".
    private static List<Attempt> ReadHeads(IFileSystem fileSystem, string folder, List<OutputDiffEntry> entries)
    {
        var unreadable = new List<Unreadable>();
        List<Attempt> attempts;
        try
        {
            attempts = Read(fileSystem, folder, unreadable);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            attempts = [];
            unreadable.Add(new Unreadable(".", $"{folder} cannot be read: {exception.Message}"));
        }

        entries.AddRange(unreadable.Select(file => new OutputDiffEntry(file.Folder, null, null, null, OutputDiffStatus.Unread, null, file.Note, null)));
        return attempts;
    }

    // The output models below the folder; each file that cannot be read is in unreadable, by its folder. A folder that
    // cannot be walked throws its IOException or UnauthorizedAccessException.
    private static List<Attempt> Read(IFileSystem fileSystem, string folder, List<Unreadable> unreadable)
    {
        var root = fileSystem.Path.GetFullPath(folder);
        var attempts = new List<Attempt>();
        if (!fileSystem.Directory.Exists(root))
        {
            return attempts;
        }

        // Walked at once, so an error of the walk is the folder's and not a file's.
        var files = fileSystem.Directory.EnumerateFiles(root, OutputModelFile.FileName, SearchOption.AllDirectories)
            .Where(path => string.Equals(fileSystem.Path.GetFileName(path), OutputModelFile.FileName, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var path in files)
        {
            var where = Relative(fileSystem, root, fileSystem.Path.GetDirectoryName(path) ?? root);
            try
            {
                attempts.Add(new Attempt(new ComparedRecording(OutputModelFile.Read(fileSystem.File.ReadAllText(path, Utf8))), where, []));
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                unreadable.Add(new Unreadable(where, $"{where}/{OutputModelFile.FileName} cannot be read: {exception.Message}"));
            }
        }

        return attempts;
    }

    // The attempt with the timeline and the input model of its folder, each when it is there; one that cannot be read is
    // a note of the attempt.
    private static Attempt WithFiles(IFileSystem fileSystem, string root, Attempt attempt)
    {
        var notes = new List<string>();
        T? Read<T>(string file, Func<string, T> read)
            where T : class
        {
            var path = fileSystem.Path.GetFullPath(fileSystem.Path.Combine(root, attempt.Folder, file));
            try
            {
                return fileSystem.File.Exists(path) ? read(fileSystem.File.ReadAllText(path, Utf8)) : null;
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                notes.Add($"{attempt.Folder}/{file} cannot be read: {exception.Message}");
                return null;
            }
        }

        var recording = attempt.Recording with
        {
            Timeline = Read(TimelineFile.FileName, TimelineFile.Read),
            Input = Read(InputModelFile.FileName, InputModelFile.Read),
        };
        return attempt with { Recording = recording, Notes = notes };
    }

    // The highest attempt that passed of each test id and layout, in the order of the files.
    private static List<Attempt> Latest(IEnumerable<Attempt> attempts)
    {
        return attempts
            .Where(attempt => attempt.Model.Outcome == TestOutcome.Passed)
            .GroupBy(KeyOf)
            .Select(group => group.MaxBy(attempt => attempt.Model.Attempt)!)
            .ToList();
    }

    private static (string Id, string? Layout) KeyOf(Attempt attempt)
    {
        return (attempt.Model.Test.Id, attempt.Model.Layout);
    }

    // A head test without a readable base is Unread when a base file of its folder (TestFolderOf) cannot be read, else
    // new; a base file that cannot be read and is of no head test is left out.
    private static void CompareWithFolder(IFileSystem fileSystem, string folder, List<Attempt> heads, List<OutputDiffEntry> entries)
    {
        var root = fileSystem.Path.GetFullPath(folder);
        if (!fileSystem.Directory.Exists(root))
        {
            entries.AddRange(heads.Select(head => Entry(head, FirstCase(head.Model), OutputDiffStatus.Unread, null, $"the base folder {folder} does not exist")));
            return;
        }

        var unreadable = new List<Unreadable>();
        List<Attempt> read;
        try
        {
            read = Read(fileSystem, root, unreadable);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            entries.AddRange(heads.Select(head => Entry(head, FirstCase(head.Model), OutputDiffStatus.Unread, null, $"the base folder {folder} cannot be read: {exception.Message}")));
            return;
        }

        var bases = Latest(read).ToDictionary(KeyOf);
        foreach (var head in heads)
        {
            var caseId = FirstCase(head.Model);
            if (bases.TryGetValue(KeyOf(head), out var found))
            {
                var basis = WithFiles(fileSystem, root, found);
                entries.Add(Compared(head, caseId, basis, basis.Folder, null, null));
                continue;
            }

            var test = TestFolderOf(head.Folder);
            entries.Add(unreadable.FirstOrDefault(file => string.Equals(TestFolderOf(file.Folder), test, StringComparison.Ordinal)) is { } broken
                ? Entry(head, caseId, OutputDiffStatus.Unread, broken.Folder, broken.Note)
                : Entry(head, caseId, OutputDiffStatus.New, null, null));
        }
    }

    private static async Task CompareWithRecordingsAsync(
        Func<CaseSystem> caseSystem,
        ICommitAncestry ancestry,
        string head,
        string since,
        List<Attempt> heads,
        List<OutputDiffEntry> entries,
        CancellationToken cancellationToken)
    {
        if (heads.Count == 0)
        {
            return;
        }

        CaseSystem system;
        ITestRecordingSource source;
        try
        {
            system = caseSystem();
            source = system.CreateRecordingSource();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // No recordings to read: every case of every test is not compared.
            foreach (var attempt in heads)
            {
                var links = attempt.Model.Test.Cases.Select(link => link.Id.Trim()).Distinct(StringComparer.Ordinal).ToList();
                entries.AddRange(links.Count == 0
                    ? [Entry(attempt, null, OutputDiffStatus.Unread, null, exception.Message)]
                    : links.Select(id => Entry(attempt, id, OutputDiffStatus.Unread, null, exception.Message)));
            }

            return;
        }

        var recordings = new Recordings(source, ancestry, RecordingSetName.ShortCommit(head), since);
        foreach (var attempt in heads)
        {
            List<string> cases;
            try
            {
                cases = attempt.Model.Test.Cases
                    .Where(link => link.AppliesTo(system.System))
                    .Select(link => system.CanonicalCaseId(link.Id))
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                entries.Add(Entry(attempt, FirstCase(attempt.Model), OutputDiffStatus.Unread, null, exception.Message));
                continue;
            }

            if (cases.Count == 0)
            {
                entries.Add(Entry(attempt, null, OutputDiffStatus.New, null, $"the test links no case of {system.System}"));
                continue;
            }

            foreach (var caseId in cases)
            {
                entries.Add(await recordings.CompareAsync(attempt, caseId, cancellationToken));
            }
        }
    }

    // The entry of a head that is compared, with older as the key of its base when that is a published set. The notes are
    // the base's own one (note), then those of the files that could not be read, and of the pairing of the steps.
    private static OutputDiffEntry Compared(Attempt head, string? caseId, Attempt basis, string name, string? older, string? note)
    {
        OutputDiff diff;
        try
        {
            diff = OutputModelDiff.Compare(basis.Recording, head.Recording);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Files that no writer of ours makes; one test must not end the report of the others.
            return Entry(head, caseId, OutputDiffStatus.Unread, name, $"the outputs cannot be compared: {exception.Message}") with { Older = older };
        }

        var notes = string.Join("; ", new[] { note }.Concat(basis.Notes).Concat(head.Notes).Append(diff.PairingNote).OfType<string>());
        return Entry(head, caseId, diff.Same ? OutputDiffStatus.Same : OutputDiffStatus.Changed, name, notes.Length == 0 ? null : notes) with { Diff = diff, Older = older };
    }

    private static OutputDiffEntry Entry(Attempt head, string? caseId, OutputDiffStatus status, string? name, string? note)
    {
        var test = head.Model.Test;
        return new OutputDiffEntry(NameOf(test), test.Variant, caseId, head.Model.Layout, status, name, note, null) { Newer = PublishedKeyOf(head, caseId) };
    }

    // The key of the set that an attempt's recording is published as. TestScope.PublishRecordingAsync gives the publisher
    // the start of the attempt, Recording:Commit and the test's variant, and RecordingSetName.Create makes the name of
    // them; the timeline of the attempt has the same start (run.startedAt, whose day in its own offset names the set) and,
    // because a run that publishes must have Recording:Commit, the same commit (run.commit). So nothing is known without a
    // timeline or a case, and whether the set was published at all is not known here either: a preview has a key too.
    private static string? PublishedKeyOf(Attempt attempt, string? caseId)
    {
        if (caseId is null || attempt.Recording.Timeline?.Run is not { StartedAt: { } startedAt } run)
        {
            return null;
        }

        try
        {
            return KeyOf(RecordingSetName.Create(caseId, startedAt, run.Commit ?? LocalCommit, attempt.Model.Test.Variant));
        }
        catch (ArgumentException)
        {
            // A commit or a variant that cannot name a set: the publisher refuses it too.
            return null;
        }
    }

    // The id of the test's first case link, as written; null without one.
    private static string? FirstCase(OutputModelFile head)
    {
        return head.Test.Cases.Count > 0 ? head.Test.Cases[0].Id : null;
    }

    // By test, variant, case and layout, a missing value first.
    private static IReadOnlyList<OutputDiffEntry> Sorted(IEnumerable<OutputDiffEntry> entries)
    {
        return entries
            .OrderBy(entry => entry.Test, StringComparer.Ordinal)
            .ThenBy(entry => entry.Variant, StringComparer.Ordinal)
            .ThenBy(entry => entry.Case, StringComparer.Ordinal)
            .ThenBy(entry => entry.Layout, StringComparer.Ordinal)
            .ToArray();
    }

    // The path below the root with '/', "." for the root itself.
    private static string Relative(IFileSystem fileSystem, string root, string path)
    {
        var relative = fileSystem.Path.GetRelativePath(root, path).Replace('\\', '/');
        return relative.Length == 0 ? "." : relative;
    }

    // The test's part of a folder below an artifacts folder, <Class>/<Test> of ArtifactCollector: its last two segments
    // without an attempt-n, so the same test pairs in two runs and in any attempt.
    private static string TestFolderOf(string folder)
    {
        var segments = folder.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (segments.Count > 0 && IsAttempt(segments[^1]))
        {
            segments.RemoveAt(segments.Count - 1);
        }

        return string.Join('/', segments.TakeLast(2));
    }

    private static bool IsAttempt(string segment)
    {
        const string prefix = "attempt-";
        return segment.Length > prefix.Length
            && segment.StartsWith(prefix, StringComparison.Ordinal)
            && segment[prefix.Length..].All(char.IsAsciiDigit);
    }

    // An attempt by its folder below the artifacts folder (for a published set, its base name), with the notes of its
    // files that cannot be read.
    private sealed record Attempt(ComparedRecording Recording, string Folder, IReadOnlyList<string> Notes)
    {
        public OutputModelFile Model => Recording.Output;
    }

    // A file that cannot be read: its folder below the artifacts folder, and the note.
    private sealed record Unreadable(string Folder, string Note);

    // The recordings of the case system for one run: the sets of a case, the ancestry of a commit and the files of a set,
    // each read once.
    private sealed class Recordings(ITestRecordingSource source, ICommitAncestry ancestry, string headCommit, string since)
    {
        private readonly Dictionary<string, IReadOnlyList<RecordingSet>> sets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CommitAncestry> commits = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, OutputModelFile> models = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Attempt> bases = new(StringComparer.Ordinal);

        public async Task<OutputDiffEntry> CompareAsync(Attempt head, string caseId, CancellationToken cancellationToken)
        {
            IReadOnlyList<RecordingSet> listed;
            try
            {
                listed = await SetsAsync(caseId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Entry(head, caseId, OutputDiffStatus.Unread, null, $"the recordings of case {caseId} cannot be read: {exception.Message}");
            }

            if (listed.Count == 0)
            {
                return Entry(head, caseId, OutputDiffStatus.New, null, null);
            }

            var candidates = listed
                .Where(set => set.Complete
                    && string.Equals(set.Variant, head.Model.Test.Variant, StringComparison.Ordinal)
                    && !string.Equals(set.Commit, headCommit, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(set.Commit, LocalCommit, StringComparison.OrdinalIgnoreCase)
                    && set.Find(RecordingSetFiles.Output) is not null)
                .ToList();

            // The known ancestors first, newest first; a set of unknown ancestry only when there is none.
            var unknown = new List<RecordingSet>();
            foreach (var set in candidates)
            {
                var known = AncestryOf(set.Commit);
                if (known == CommitAncestry.Unknown)
                {
                    unknown.Add(set);
                    continue;
                }

                if (known == CommitAncestry.Ancestor && await BaseAsync(head, caseId, set, PassedOver(head.Model, unknown), cancellationToken) is { } entry)
                {
                    return entry;
                }
            }

            foreach (var set in unknown)
            {
                if (await BaseAsync(head, caseId, set, UnknownAncestryNote, cancellationToken) is { } entry)
                {
                    return entry;
                }
            }

            return Entry(head, caseId, OutputDiffStatus.New, null, NoBaseNote);
        }

        // The note of a base for the newer sets of unknown ancestry, newest first; null without one. A set of another
        // layout is no base for the head and does not count, but only its output model names its layout: it is left out
        // when the model was read before (for another test of the case), and not downloaded for a note.
        private string? PassedOver(OutputModelFile head, List<RecordingSet> unknown)
        {
            var passed = unknown
                .Where(set => !models.TryGetValue(set.Find(RecordingSetFiles.Output)!.Locator, out var model)
                    || string.Equals(model.Layout, head.Layout, StringComparison.Ordinal))
                .ToList();
            return passed.Count == 0 ? null : PassedOverNote(passed[0].BaseName, passed.Count);
        }

        private async Task<IReadOnlyList<RecordingSet>> SetsAsync(string caseId, CancellationToken cancellationToken)
        {
            if (!sets.TryGetValue(caseId, out var listed))
            {
                sets[caseId] = listed = await source.ListAsync(caseId, cancellationToken);
            }

            return listed;
        }

        private CommitAncestry AncestryOf(string commit)
        {
            if (!commits.TryGetValue(commit, out var known))
            {
                commits[commit] = known = ancestry.Of(commit, since);
            }

            return known;
        }

        // The entry of the head against the set, when the set's output model has the head's layout; null for another
        // layout. A model that cannot be read makes the test Unread.
        private async Task<OutputDiffEntry?> BaseAsync(Attempt head, string caseId, RecordingSet set, string? note, CancellationToken cancellationToken)
        {
            var file = set.Find(RecordingSetFiles.Output)!;
            if (!models.TryGetValue(file.Locator, out var model))
            {
                try
                {
                    models[file.Locator] = model = OutputModelFile.Read(await TextOfAsync(file, cancellationToken));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Entry(head, caseId, OutputDiffStatus.Unread, set.BaseName, $"{file.Name} cannot be read: {exception.Message}") with { Older = KeyOf(set.BaseName) };
                }
            }

            if (!string.Equals(model.Layout, head.Model.Layout, StringComparison.Ordinal))
            {
                return null;
            }

            if (!bases.TryGetValue(file.Locator, out var basis))
            {
                bases[file.Locator] = basis = await WithFilesAsync(set, model, cancellationToken);
            }

            return Compared(head, caseId, basis, set.BaseName, KeyOf(set.BaseName), note);
        }

        // The set's recording with its timeline and its input model, each when the set has it; one that cannot be read is
        // a note of the base.
        private async Task<Attempt> WithFilesAsync(RecordingSet set, OutputModelFile model, CancellationToken cancellationToken)
        {
            var notes = new List<string>();
            async Task<T?> ReadAsync<T>(RecordingSetFileKind kind, Func<string, T> read)
                where T : class
            {
                if (set.Find(kind) is not { } file)
                {
                    return null;
                }

                try
                {
                    return read(await TextOfAsync(file, cancellationToken));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    notes.Add($"{file.Name} cannot be read: {exception.Message}");
                    return null;
                }
            }

            var recording = new ComparedRecording(
                model,
                await ReadAsync(RecordingSetFiles.Timeline, TimelineFile.Read),
                await ReadAsync(RecordingSetFiles.Input, InputModelFile.Read));
            return new Attempt(recording, set.BaseName, notes);
        }

        private async Task<string> TextOfAsync(RecordingSetFile file, CancellationToken cancellationToken)
        {
            await using var content = await source.OpenAsync(file, cancellationToken);
            using var reader = new StreamReader(content, Utf8);
            return await reader.ReadToEndAsync(cancellationToken);
        }
    }
}
