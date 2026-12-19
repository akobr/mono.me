using System.Diagnostics;
using System.IO.Abstractions;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Which tests a recording run records. Changed: the tests the work since the merge base with a base ref (origin/main)
// changed, committed or not: a test method that is new or whose tokens changed, and every test that uses the name of a
// member that changed, was added or was removed in a file outside Tests/ (a page object, a helper of PlatformTest; by
// name, so it may take a test more than needed, never one less), Narration/ and Checks/ (the checks of the tests'
// sources, which no test uses). All, Cases (ids of the case system, in any form its CanonicalCaseId reads: Testiny's 2
// or TC-2, a reference of repository mode or its alias) and Area (a folder of Tests/) select by the source as it is.
// Only tests that link a case are recordings; their case ids are in the case system's canonical form (TestNarration).
public sealed class RecordingSelector
{
    public const string ProjectFolder = "src/Platform/UI.Admin.AutomationTests/src";

    private const string TestsFolder = "Tests/";

    // The folders of the plain checks of the sources (NarrationTests, RegexOptionsTests): no test uses their members.
    private static readonly string[] CheckFolders = ["Narration/", "Checks/"];

    private readonly IFileSystem fileSystem;
    private readonly string repository;
    private readonly Func<string, string?> normalizeCaseId;
    private readonly Func<IReadOnlyList<string>, string> git;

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

    public IReadOnlyList<NarratedTest> Tests()
    {
        return [.. TestNarration.Read(fileSystem, fileSystem.Path.Combine(repository, ProjectFolder, "Tests"), normalizeCaseId).Where(test => test.Cases.Count > 0)];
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

    public IReadOnlyList<SelectedTest> Changed(string baseRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseRef);

        var mergeBase = git(["merge-base", baseRef, "HEAD"]).Trim();
        var changedFiles = (git(["diff", "--name-only", mergeBase, "--", ProjectFolder]) + "\n" + git(["ls-files", "--others", "--exclude-standard", "--", ProjectFolder]))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var tests = Tests();
        var selected = new Dictionary<string, SelectedTest>(StringComparer.Ordinal);
        var changedMembers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in changedFiles)
        {
            var relative = path[(ProjectFolder.Length + 1)..];
            var current = Current(path);
            var previous = Previous(mergeBase, path);
            if (relative.StartsWith(TestsFolder, StringComparison.Ordinal))
            {
                var below = relative[TestsFolder.Length..];
                var before = previous is null ? [] : TestNarration.Parse(below, previous, normalizeCaseId).ToDictionary(test => test.Name, test => test.SourceHash, StringComparer.Ordinal);
                foreach (var test in current is null ? [] : TestNarration.Parse(below, current, normalizeCaseId))
                {
                    if (!before.TryGetValue(test.Name, out var hash))
                    {
                        Add(test, "new test");
                    }
                    else if (hash != test.SourceHash)
                    {
                        Add(test, "test changed");
                    }
                }
            }
            else if (!CheckFolders.Any(folder => relative.StartsWith(folder, StringComparison.Ordinal)))
            {
                var before = previous is null ? new Dictionary<string, string>() : TestNarration.MemberHashes(previous);
                var after = current is null ? new Dictionary<string, string>() : TestNarration.MemberHashes(current);
                changedMembers.UnionWith(after.Where(member => !before.TryGetValue(member.Key, out var hash) || hash != member.Value).Select(member => member.Key));
                changedMembers.UnionWith(before.Keys.Where(name => !after.ContainsKey(name)));
            }
        }

        foreach (var test in tests)
        {
            var used = test.Identifiers.Where(changedMembers.Contains).Order(StringComparer.Ordinal).ToList();
            if (used.Count > 0)
            {
                Add(test, $"uses {string.Join(", ", used.Take(3))}{(used.Count > 3 ? ", …" : string.Empty)}");
            }
        }

        return [.. selected.Values.OrderBy(item => item.Test.Area, StringComparer.Ordinal).ThenBy(item => item.Test.Name, StringComparer.Ordinal)];

        void Add(NarratedTest test, string reason)
        {
            if (test.Cases.Count == 0)
            {
                return;
            }

            // The test as it is now: the hash of the current source.
            var currentTest = tests.FirstOrDefault(item => item.Name == test.Name) ?? test;
            selected.TryAdd(test.Name, new SelectedTest(currentTest, reason));
        }
    }

    private static string Git(string repository, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = repository, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed ({process.ExitCode}): {error.Trim()}");
        }

        return output;
    }

    private string? Current(string path)
    {
        var full = fileSystem.Path.Combine(repository, path);
        return fileSystem.File.Exists(full) ? fileSystem.File.ReadAllText(full) : null;
    }

    private string? Previous(string commit, string path)
    {
        try
        {
            return git(["show", $"{commit}:{path}"]);
        }
        catch (InvalidOperationException)
        {
            // Not in the merge base: a new file.
            return null;
        }
    }

    // A selected test and why.
    public sealed record SelectedTest(NarratedTest Test, string Reason);
}
