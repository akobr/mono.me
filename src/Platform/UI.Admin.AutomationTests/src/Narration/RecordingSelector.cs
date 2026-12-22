using System.Diagnostics;
using System.IO.Abstractions;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Which tests a recording run records. Only tests that link a case are recordings, and a variant with $skip is none;
// their case ids are in the case system's canonical form (TestNarration). All, Cases (ids of the case system, in any form
// its CanonicalCaseId reads: Testiny's 2 or TC-2, a reference of repository mode or its alias) and Area (a folder of
// Tests/) select by the source as it is. Changed takes what the work since the merge base with a base ref (origin/main)
// changed, committed or not, in the code that runs in the tests (SourceFolders, without bin/, obj/ and the suite's
// Narration/ and Checks/, whose checks of the sources no test uses) and in the JSON models of Tests/:
// - a test, a variant or a model that is new or changed: the tests of both states are compared by name and source hash,
//   over all files, so a test class that moves is no new test;
// - every test that reaches a changed declaration (SourceDeclarations: a page object, a helper, a step of
//   Automation.Shared) through the code it uses (SourceGraph). A file that only moves, or only changes its namespace or
//   an access modifier, changes no declaration; a declaration that no test with a case reaches is Unused, and so is a
//   removed one (its callers changed too and are taken for that).
// git's text is read as UTF-8 and compared with "\r\n" as "\n" in the tokens, so a checkout with CRLF changes nothing.
public sealed class RecordingSelector
{
    // The folder of the admin UI tests, relative to the repository: the tests, the snapshot and the annotations are there.
    public const string ProjectFolder = "src/Platform/UI.Admin.AutomationTests/src";

    // The folders whose code runs in the admin UI tests, relative to the repository.
    public static readonly IReadOnlyList<string> SourceFolders = [ProjectFolder, "src/Platform/UI.Admin.Automation/src", "src/Platform/Automation.Shared/src"];

    private const string TestsFolder = "Tests/";

    // The build output of a folder, and the folders of the suite's plain checks of the sources (NarrationTests,
    // RegexOptionsTests), whose members no test uses.
    private static readonly string[] BuildFolders = ["bin/", "obj/"];
    private static readonly string[] CheckFolders = ["Narration/", "Checks/"];

    private readonly IFileSystem fileSystem;
    private readonly string repository;
    private readonly Func<string, string?> normalizeCaseId;
    private readonly Func<IReadOnlyList<string>, string> git;
    private readonly Dictionary<string, IReadOnlySet<string>?> changedSince = new(StringComparer.Ordinal);

    // normalizeCaseId: the case system's (CaseSystem.CanonicalCaseId), the canonical form of an id (for an alias, the id
    // of its case) or null for an id the system does not read.
    public RecordingSelector(IFileSystem fileSystem, string repository, Func<string, string?> normalizeCaseId, Func<IReadOnlyList<string>, string>? git = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentNullException.ThrowIfNull(normalizeCaseId);

        this.fileSystem = fileSystem;
        this.repository = repository;
        this.normalizeCaseId = normalizeCaseId;
        this.git = git ?? (arguments => Git(repository, arguments));
    }

    // The tests that can be recorded: those that link a case, without a skipped variant.
    public IReadOnlyList<NarratedTest> Tests()
    {
        return [.. TestNarration.Read(fileSystem, fileSystem.Path.Combine(repository, ProjectFolder, "Tests"), normalizeCaseId).Where(IsRecorded)];
    }

    public IReadOnlyList<SelectedTest> All()
    {
        return [.. Tests().Select(test => new SelectedTest(test, "all"))];
    }

    // The tests that link any of the cases; an id is taken in the case system's canonical form, as the tests' links are.
    public IReadOnlyList<SelectedTest> Cases(IReadOnlyCollection<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var canonical = ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => normalizeCaseId(id) ?? id.Trim()).ToHashSet(StringComparer.Ordinal);
        return [.. Tests().Where(test => test.Cases.Any(canonical.Contains)).Select(test => new SelectedTest(test, $"case {string.Join(", ", test.Cases)}"))];
    }

    public IReadOnlyList<SelectedTest> Area(string area)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(area);
        return [.. Tests().Where(test => string.Equals(test.Area, area, StringComparison.OrdinalIgnoreCase)).Select(test => new SelectedTest(test, $"area {test.Area}"))];
    }

    // The tests that the work since the merge base with baseRef changed or that reach a change, by area and name; Unused,
    // the changed declarations that no test with a case reaches. Throws InvalidOperationException when git fails.
    public ChangedSelection Changed(string baseRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseRef);

        var mergeBase = git(["merge-base", baseRef, "HEAD"]).Trim();
        var diff = Diff(mergeBase);
        if (diff.Files.Count == 0)
        {
            return new ChangedSelection([], []);
        }

        var before = TestsOf(diff.Before, tolerateModels: true);
        var after = TestsOf(diff.After, tolerateModels: false);

        // The test methods are compared as tests; the other declarations through the code that reaches them.
        var testMethods = before.Concat(after).Select(test => test.MethodName).ToHashSet(StringComparer.Ordinal);
        var changed = diff.Declarations.Where(key => !testMethods.Contains(key)).ToList();
        var recorded = after.Where(IsRecorded).ToList();
        var reached = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var unused = new List<string>();
        if (changed.Count > 0)
        {
            var graph = SourceGraph.Build(CodeOf(diff.After));
            var methods = recorded.Select(test => test.MethodName).ToHashSet(StringComparer.Ordinal);
            foreach (var key in changed)
            {
                var users = graph.UsersOf(key).Where(methods.Contains).ToList();
                if (users.Count == 0)
                {
                    unused.Add(key);
                }

                foreach (var user in users)
                {
                    Members(reached, user).Add(key);
                }
            }
        }

        // Two test classes of one name in two namespaces share their tests' names, as their declarations share a key: a
        // test is unchanged when one old test of its name has its hash.
        var old = before.Where(test => !test.Skipped).ToLookup(test => test.Name, StringComparer.Ordinal);
        var oldMethods = before.Select(test => test.MethodName).ToHashSet(StringComparer.Ordinal);
        var selected = new List<SelectedTest>();
        foreach (var test in recorded)
        {
            var members = reached.TryGetValue(test.MethodName, out var found) ? found.Order(StringComparer.Ordinal).ToList() : [];
            var reason = ReasonOf(test, [.. old[test.Name]], oldMethods);

            if (reason is not null)
            {
                selected.Add(new SelectedTest(test, reason) { Members = members });
            }
            else if (members.Count > 0)
            {
                // A change of the test's own class (its header or a helper) is the test's own.
                var own = members.Any(key => key == test.Class || key.StartsWith(test.Class + ".", StringComparison.Ordinal));
                var named = string.Join(", ", members.Take(3)) + (members.Count > 3 ? ", …" : string.Empty);
                selected.Add(new SelectedTest(test, $"uses {named}") { Members = members, Direct = own });
            }
        }

        return new ChangedSelection(
            [.. selected.OrderBy(item => item.Test.Area, StringComparer.Ordinal).ThenBy(item => item.Test.Name, StringComparer.Ordinal)],
            unused);

        // The first reason of a test that changed itself; null when only code that it uses can have changed. was: the old
        // tests of its name, one unless two classes share the name.
        static string? ReasonOf(NarratedTest test, IReadOnlyList<NarratedTest> was, IReadOnlySet<string> oldMethods)
        {
            if (was.Count == 0)
            {
                return test.Variant is not null && oldMethods.Contains(test.MethodName) ? "new variant" : "new test";
            }

            if (was.Any(item => item.SourceHash == test.SourceHash))
            {
                return null;
            }

            return was.Any(item => item.MethodHash == test.MethodHash) ? "model changed" : "test changed";
        }
    }

    // The keys of the declarations that differ between a commit and the working tree (SourceDeclarations, in the code of
    // SourceFolders); null when git does not know the commit, e.g. a short one of another repository or an ambiguous one.
    // Kept per commit.
    public IReadOnlySet<string>? ChangedSince(string commit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        if (!changedSince.TryGetValue(commit, out var keys))
        {
            string? resolved;
            try
            {
                resolved = git(["rev-parse", "--verify", "--quiet", $"{commit}^{{commit}}"]).Trim();
            }
            catch (InvalidOperationException)
            {
                resolved = null;
            }

            keys = string.IsNullOrEmpty(resolved) ? null : Diff(resolved).Declarations.ToHashSet(StringComparer.Ordinal);
            changedSince[commit] = keys;
        }

        return keys;
    }

    // The code of SourceFolders in the working tree, by path relative to the repository: what the source graph of Changed
    // reads.
    internal IReadOnlyDictionary<string, string> Code()
    {
        return CodeOf(Current());
    }

    private static string Git(string repository, IReadOnlyList<string> arguments)
    {
        // UTF-8, not the console's code page: a literal with "…" or "é" is the text of the working tree.
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed ({process.ExitCode}): {error.GetAwaiter().GetResult().Trim()}");
        }

        return output;
    }

    private static bool IsRecorded(NarratedTest test)
    {
        return test.Cases.Count > 0 && !test.Skipped;
    }

    private static List<string> Members(Dictionary<string, List<string>> reached, string test)
    {
        if (!reached.TryGetValue(test, out var members))
        {
            reached[test] = members = [];
        }

        return members;
    }

    // Whether a path (relative to the repository, with '/') is code that runs in the tests: a .cs file of a source folder,
    // not in its build output or in the suite's checks of the sources.
    private static bool IsCode(string path)
    {
        if (!path.EndsWith(".cs", StringComparison.Ordinal) || FolderOf(path) is not { } folder)
        {
            return false;
        }

        var relative = path[(folder.Length + 1)..];
        return !BuildFolders.Any(build => relative.StartsWith(build, StringComparison.Ordinal))
            && !(folder == ProjectFolder && CheckFolders.Any(check => relative.StartsWith(check, StringComparison.Ordinal)));
    }

    // A JSON model file: a .json below Tests/ of the suite.
    private static bool IsModel(string path)
    {
        return path.EndsWith(".json", StringComparison.Ordinal) && path.StartsWith($"{ProjectFolder}/{TestsFolder}", StringComparison.Ordinal);
    }

    private static string? FolderOf(string path)
    {
        return SourceFolders.FirstOrDefault(folder => path.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    private static IReadOnlyDictionary<string, string> CodeOf(IReadOnlyDictionary<string, string> state)
    {
        return state.Where(file => IsCode(file.Key)).ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
    }

    private static bool Parses(string models, string className)
    {
        try
        {
            ScenarioModels.Parse(models, $"{className}.json");
            return true;
        }
        catch (ScenarioModelException)
        {
            return false;
        }
    }

    // The changed files since the commit, the sources as they were then and as they are now, and the declarations that
    // differ in the changed .cs files (all of them, the test methods too).
    private SourceDiff Diff(string commit)
    {
        var listed = git(["diff", "--name-only", commit, "--no-renames", "--", .. SourceFolders]) + "\n"
            + git(["ls-files", "--others", "--exclude-standard", "--", .. SourceFolders]);
        var files = listed
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(path => IsCode(path) || IsModel(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0)
        {
            return new SourceDiff(files, new Dictionary<string, string>(), new Dictionary<string, string>(), []);
        }

        var after = Current();
        var before = new Dictionary<string, string>(after, StringComparer.Ordinal);
        foreach (var path in files)
        {
            if (Previous(commit, path) is { } text)
            {
                before[path] = text;
            }
            else
            {
                before.Remove(path);
            }
        }

        var code = files.Where(IsCode).ToList();
        var declarations = SourceDeclarations.Changed(
            code.Where(before.ContainsKey).Select(path => before[path]),
            code.Where(after.ContainsKey).Select(path => after[path]));
        return new SourceDiff(files, before, after, declarations);
    }

    // The code of the source folders and the models of Tests/ in the working tree, by path relative to the repository.
    private Dictionary<string, string> Current()
    {
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in SourceFolders)
        {
            var root = fileSystem.Path.Combine(repository, folder);
            if (!fileSystem.Directory.Exists(root))
            {
                continue;
            }

            // Not into the build output, which holds many files (Playwright's driver among them).
            var files = fileSystem.Directory.EnumerateFiles(root)
                .Concat(fileSystem.Directory.EnumerateDirectories(root)
                    .Where(directory => !BuildFolders.Contains($"{fileSystem.Path.GetFileName(directory)}/", StringComparer.Ordinal))
                    .SelectMany(directory => fileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)));
            foreach (var file in files)
            {
                var path = $"{folder}/{fileSystem.Path.GetRelativePath(root, file).Replace('\\', '/')}";
                if (IsCode(path) || IsModel(path))
                {
                    state[path] = fileSystem.File.ReadAllText(file);
                }
            }
        }

        return state;
    }

    private string? Previous(string commit, string path)
    {
        try
        {
            return git(["show", $"{commit}:{path}"]);
        }
        catch (InvalidOperationException)
        {
            // Not in the commit: a new file.
            return null;
        }
    }

    // The tests of a state with their models. In the old state a model file that does not parse counts as absent, so
    // its variants are new; in the current state it stops the selection with its problems.
    private List<NarratedTest> TestsOf(IReadOnlyDictionary<string, string> state, bool tolerateModels)
    {
        var prefix = $"{ProjectFolder}/{TestsFolder}";
        var tests = new List<NarratedTest>();
        foreach (var (path, text) in state.Where(file => file.Key.StartsWith(prefix, StringComparison.Ordinal) && IsCode(file.Key)).OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            var folder = path[..path.LastIndexOf('/')];
            tests.AddRange(TestNarration.Parse(path[prefix.Length..], text, normalizeCaseId, className =>
            {
                var models = state.GetValueOrDefault($"{folder}/{className}.json");
                return models is not null && tolerateModels && !Parses(models, className) ? null : models;
            }));
        }

        return tests;
    }

    // A selected test and why. Members: the changed declarations the test reaches, in ordinal order (Changed fills them,
    // also for a test that changed itself). Direct: the test, its class or its model changed, and not only code that it
    // uses; All, Cases and Area give direct tests without members.
    public sealed record SelectedTest(NarratedTest Test, string Reason)
    {
        // The changed declarations the test reaches, in ordinal order.
        public IReadOnlyList<string> Members { get; init; } = [];

        // The test, its class or its model changed, and not only code that it uses.
        public bool Direct { get; init; } = true;
    }

    // Unused: changed declarations that no test with a case reaches.
    public sealed record ChangedSelection(IReadOnlyList<SelectedTest> Tests, IReadOnlyList<string> Unused);

    // The changed files (relative to the repository), the sources of both states (code and models), and the declarations
    // that differ.
    private sealed record SourceDiff(IReadOnlyList<string> Files, IReadOnlyDictionary<string, string> Before, IReadOnlyDictionary<string, string> After, IReadOnlyList<string> Declarations);
}
