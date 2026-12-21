using System.IO.Abstractions;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// The case files of a suite: their folders mirror Tests/, cases/<folder of Tests>/<class>/<id>.md, e.g.
// cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md. Load reads them; Validate is the reusable check that a suite calls
// from a plain test, with its tests (RepositoryTest) and its test management providers, and returns the problems (empty
// when the files are right). Its rules:
// - every file parses, and its id is its file name;
// - the ids are unique, and so are the aliases of each system (compared in the system's canonical form when its
//   provider is given); no alias is the id of another case, or an alias of another case in another system, since a link
//   finds a case by the alias alone;
// - no id is one that another system reads as its own (NormalizeCaseId of every other provider is null for it), and an
//   alias of a given provider's system is one of its ids;
// - the file names its test, the test exists, the file is in the folder of the test's class and the class
//   (<Folder>/<Class>/), and the test links the case: by its id or one of its aliases;
// - every test that links a case has its file: a link meant for the repository that no other system reads as its own
//   (e.g. [TestCase("SCH-TYP-06")]) needs a case file, while one that another system reads (e.g. [TestCase(491)] of
//   Testiny) needs one only to be found by its alias.
public static class RepositoryCases
{
    public const string FileExtension = ".md";

    // A file of the folder that is not a case: a note for people about the folder.
    public const string ReadmeFile = "README.md";

    // The cases below the folder (the full path is taken from the current directory for a relative one); a folder that
    // does not exist gives an empty catalog (Exists false), and a file that cannot be read a problem.
    public static RepositoryCaseCatalog Load(string path, IFileSystem? fileSystem = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        fileSystem ??= new FileSystem();
        var root = fileSystem.Path.GetFullPath(path);
        if (!fileSystem.Directory.Exists(root))
        {
            return RepositoryCaseCatalog.Empty(root);
        }

        var files = fileSystem.Directory.EnumerateFiles(root, "*" + FileExtension, SearchOption.AllDirectories)
            .Where(file => file.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fileSystem.Path.GetFileName(file), ReadmeFile, StringComparison.OrdinalIgnoreCase))
            .Select(file => (Full: file, Relative: fileSystem.Path.GetRelativePath(root, file).Replace('\\', '/')))
            .OrderBy(file => file.Relative, StringComparer.Ordinal)
            .Select(file => Read(fileSystem, file.Full, file.Relative))
            .ToArray();
        return new RepositoryCaseCatalog(root, exists: true, files);
    }

    // The problems of the case files of the folder with the suite's tests. systems: the suite's test management
    // providers (IUiAutomationSetup.TestManagementProviders); the repository's own is left out, and without others every
    // link meant for the repository needs its file.
    public static IReadOnlyList<string> Validate(
        string path,
        IEnumerable<RepositoryTest> tests,
        IEnumerable<ITestManagementProvider>? systems = null,
        IFileSystem? fileSystem = null)
    {
        return Validate(Load(path, fileSystem), tests, systems);
    }

    public static IReadOnlyList<string> Validate(RepositoryCaseCatalog catalog, IEnumerable<RepositoryTest> tests, IEnumerable<ITestManagementProvider>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(tests);

        var problems = new List<string>();
        if (!catalog.Exists)
        {
            problems.Add($"The cases folder {catalog.Root} does not exist.");
        }

        var others = (systems ?? [])
            .Where(provider => !string.Equals(provider.System, RepositoryProvider.SystemName, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(provider => provider.System, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var all = tests.ToArray();

        CheckFiles(catalog, problems);
        CheckIds(catalog, others, problems);
        CheckTests(catalog, all, problems);
        CheckLinks(catalog, all, others, problems);
        return problems;
    }

    // The file's name without .md: the id of a well-formed case file.
    public static string IdOfFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return name.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase) ? name[..^FileExtension.Length] : name;
    }

    private static RepositoryCaseFile Read(IFileSystem fileSystem, string path, string relative)
    {
        try
        {
            return RepositoryCaseParser.Parse(fileSystem.File.ReadAllText(path), relative);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new RepositoryCaseFile(relative, null, [new RepositoryCaseProblem(relative, null, $"cannot be read: {exception.Message}")]);
        }
    }

    // Every file parses, and its id is its file name.
    private static void CheckFiles(RepositoryCaseCatalog catalog, List<string> problems)
    {
        foreach (var file in catalog.Files)
        {
            problems.AddRange(file.Problems.Select(problem => problem.ToString()));
            if (file.Case is { } testCase && !string.Equals(testCase.Id, IdOfFile(file.Path), StringComparison.Ordinal))
            {
                problems.Add($"{file.Path}: the id is {testCase.Id}, and a case file is named after its id: {testCase.Id}{FileExtension}.");
            }
        }
    }

    // Unique ids and aliases; no id that another system reads, and the aliases of the given systems are their ids.
    private static void CheckIds(RepositoryCaseCatalog catalog, IReadOnlyList<ITestManagementProvider> others, List<string> problems)
    {
        foreach (var group in catalog.Cases.GroupBy(testCase => testCase.Id, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            problems.Add($"{group.Key} is the id of {group.Count()} files: {string.Join(", ", group.Select(testCase => testCase.Path))}.");
        }

        var aliases = catalog.Cases
            .SelectMany(testCase => testCase.Aliases.Select(alias => (Case: testCase, Alias: alias, Provider: ProviderOf(others, alias.System))))
            .ToArray();
        foreach (var group in aliases
            .GroupBy(item => (System: item.Alias.System.ToUpperInvariant(), Id: (item.Provider?.NormalizeCaseId(item.Alias.Id) ?? item.Alias.Id).ToUpperInvariant()))
            .Where(group => group.Select(item => item.Case).Distinct().Count() > 1))
        {
            var first = group.First().Alias;
            problems.Add($"The {first.System} alias {first.Id} is in {group.Select(item => item.Case).Distinct().Count()} cases: {string.Join(", ", group.Select(item => item.Case).Distinct().Select(testCase => $"{testCase.Id} ({testCase.Path})"))}.");
        }

        // One id for two cases in two systems: Find takes the alias without its system, so a link would find the first.
        foreach (var group in aliases
            .GroupBy(item => item.Alias.Id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(item => item.Case).Distinct().Count() > 1
                && group.Select(item => item.Alias.System).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
        {
            problems.Add($"The alias {group.Key} is in several systems for different cases, so a link of it finds only the first: {string.Join(", ", group.Select(item => $"{item.Case.Id} ({item.Alias.System}, {item.Case.Path})"))}.");
        }

        foreach (var (testCase, alias, provider) in aliases)
        {
            if (catalog.FindById(alias.Id) is { } other && !ReferenceEquals(other, testCase))
            {
                problems.Add($"{testCase.Path}: the {alias.System} alias {alias.Id} is the id of the case of {other.Path}, so a link of it finds that case.");
            }

            if (provider is not null && provider.NormalizeCaseId(alias.Id) is null)
            {
                problems.Add($"{testCase.Path}: the {alias.System} alias {alias.Id} is not a {provider.System} id.");
            }
        }

        foreach (var testCase in catalog.Cases)
        {
            foreach (var provider in others)
            {
                if (provider.NormalizeCaseId(testCase.Id) is { } read)
                {
                    problems.Add($"{testCase.Path}: {provider.System} reads the id {testCase.Id} as its case {read}, so a link of it would name both; give the case an id that no other system reads, such as a reference of three parts (SCH-TYP-06).");
                }
            }
        }
    }

    // The file names its test, which exists, is in the file's folder and links the case.
    private static void CheckTests(RepositoryCaseCatalog catalog, IReadOnlyList<RepositoryTest> tests, List<string> problems)
    {
        const string TestForm = "test: <Class>.<Method>, or <Class>.<Method>(<variant>) for a variant of JSON models";

        foreach (var testCase in catalog.Cases)
        {
            if (string.IsNullOrEmpty(testCase.Test))
            {
                problems.Add($"{testCase.Path}: the front matter names no test ({TestForm}).");
                continue;
            }

            var candidates = tests.Where(test => string.Equals(test.Name, testCase.Test, StringComparison.Ordinal)).ToArray();
            if (candidates.Length == 0)
            {
                problems.Add($"{testCase.Path}: its test {testCase.Test} does not exist ({TestForm}).");
                continue;
            }

            var test = candidates.FirstOrDefault(candidate => candidate.CaseFolder == testCase.Folder) ?? candidates[0];
            if (test.CaseFolder != testCase.Folder)
            {
                problems.Add($"{testCase.Path}: the case of {test.Name} belongs in {test.CaseFolder}/, the folder of its class below Tests/ and the class.");
            }

            if (!test.Links(testCase))
            {
                var links = test.Cases.Where(link => link.AppliesTo(RepositoryProvider.SystemName)).Select(link => link.Id).ToArray();
                var names = testCase.Aliases.Count == 0 ? $"its id {testCase.Id}" : $"its id {testCase.Id} or an alias ({string.Join(", ", testCase.Aliases.Select(alias => alias.Id))})";
                problems.Add($"{testCase.Path}: its test {test.Name} does not link the case ({(links.Length == 0 ? "it links no case" : $"it links {string.Join(", ", links)}")}); give it {names}.");
            }
        }
    }

    // A link meant for the repository that no other system reads needs its case file.
    private static void CheckLinks(RepositoryCaseCatalog catalog, IReadOnlyList<RepositoryTest> tests, IReadOnlyList<ITestManagementProvider> others, List<string> problems)
    {
        foreach (var test in tests)
        {
            foreach (var link in test.Cases.Where(link => link.AppliesTo(RepositoryProvider.SystemName)).DistinctBy(link => link.Id.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (catalog.Find(link.Id) is not null || catalog.FindBroken(link.Id) is not null)
                {
                    continue;
                }

                if (link.System is null && others.Any(provider => provider.NormalizeCaseId(link.Id) is not null))
                {
                    continue;
                }

                problems.Add($"{test.Name}: [TestCase(\"{link.Id.Trim()}\")] links no case file; add {test.CaseFolder}/{link.Id.Trim()}{FileExtension}.");
            }
        }
    }

    private static ITestManagementProvider? ProviderOf(IReadOnlyList<ITestManagementProvider> providers, string system)
    {
        return providers.FirstOrDefault(provider => string.Equals(provider.System, system, StringComparison.OrdinalIgnoreCase));
    }
}
