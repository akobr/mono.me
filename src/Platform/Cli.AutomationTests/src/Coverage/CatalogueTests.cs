using System.IO.Abstractions;
using System.Reflection;
using System.Text;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Repository;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// The catalogue (docs/Platform/Cli.AutomationTests/test-cases.md) against the tests of Tests/: every row has its test,
// planned in the class of its sub-folder heading under Tests/<section folder>/, with [TestCase(<Testiny id>)], the
// [Covers] of its Covers column, the role ([UserRole], Machine = [MachineOnly]), the modes (F = [FreshSignIn],
// T = [Terminal], P = [DisposableProject], X:<f> = [RequiresFeature("<f>")]; M is [MachineOnly] for the role Machine and
// a machine run otherwise, E an editor run, neither of which an attribute shows), [Elementary] for the priority Elementary,
// and the comment above it starting with the reference; and every test of Tests/ has its row. A method with JSON models
// (<Class>.json next to <Class>.cs, ScenarioModels) is one test per variant, and a row whose Test cell is
// "<Method>(<variant>)" (or "<Class>.<Method>(<variant>)" for a class of another sub-folder) plans one variant; its
// rules are those of CatalogueVariants. A row whose case has a case file of repository mode (CaseFiles) links it from
// its reference and agrees with it, and may leave its Testiny cell empty: its test then links the reference
// ([TestCase("SCH-TYP-06")]); the rules are those of CatalogueCaseFiles. Plain TUnit tests, no target; skipped when the
// test assembly runs outside the repository (the catalogue is not at hand).
[Category(CliCategories.Coverage)]
public sealed class CatalogueTests
{
    public const string TestsNamespace = "_42.Platform.Cli.AutomationTests.Tests";

    private const string TestsFolder = "src/Platform/Cli.AutomationTests/src/Tests";

    private static readonly Lazy<Loaded> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly IReadOnlyDictionary<string, Role> RoleOf = new Dictionary<string, Role>(StringComparer.Ordinal)
    {
        ["Any"] = Role.Any,
        ["Reader"] = Role.Reader,
        ["Contributor"] = Role.Contributor,
        ["Editor"] = Role.Editor,
        ["Secrets"] = Role.Secrets,
        ["Admin"] = Role.Admin,
        ["Owner"] = Role.Owner,
    };

    // The catalogue parses, and keeps its own rules: unique references and Testiny ids (the ids of each system), a Testiny
    // id in every row whose case has no case file, a reference that links the case file when there is one (and only
    // then), known priorities, roles, modes and features, the counts of the "Cases per section" table, every P case an
    // Owner case, every Machine case mode M.
    [Test]
    public async Task Catalogue_IsWellFormed()
    {
        var loaded = Current();
        var catalogue = loaded.Catalogue;
        var problems = new List<string>(catalogue.Problems);

        problems.AddRange(catalogue.Cases.GroupBy(row => row.Reference).Where(group => group.Count() > 1).Select(group => $"{group.Key} is in {group.Count()} rows (lines {string.Join(", ", group.Select(row => row.Line))})."));
        problems.AddRange(catalogue.Cases.SelectMany(row => CatalogueCaseFiles.RowProblems(row, loaded.CaseFiles)));
        problems.AddRange(catalogue.Cases.Where(row => row.TestinyId is not null).GroupBy(row => row.TestinyId).Where(group => group.Count() > 1).Select(group => $"Testiny {group.Key} is the id of {string.Join(", ", group.Select(row => row.Reference))}."));
        problems.AddRange(catalogue.Cases.GroupBy(row => row.Test).Where(group => group.Count() > 1).Select(group => $"{group.Key} is the test of {string.Join(", ", group.Select(row => row.Reference))}."));
        foreach (var row in catalogue.Cases)
        {
            if (!Catalogue.Priorities.Contains(row.Priority, StringComparer.Ordinal))
            {
                problems.Add($"{row.Reference}: unknown priority '{row.Priority}' ({string.Join(", ", Catalogue.Priorities)}).");
            }

            if (!Catalogue.Roles.Contains(row.Role, StringComparer.Ordinal))
            {
                problems.Add($"{row.Reference}: unknown role '{row.Role}' ({string.Join(", ", Catalogue.Roles)}).");
            }

            foreach (var mode in row.Modes.Where(mode => !Catalogue.PlainModes.Contains(mode, StringComparer.Ordinal) && !mode.StartsWith("X:", StringComparison.Ordinal)))
            {
                problems.Add($"{row.Reference}: unknown mode '{mode}' ({string.Join(", ", Catalogue.PlainModes)}, X:<Feature>).");
            }

            foreach (var feature in row.Features.Where(feature => !CliFeatures.All.Contains(feature, StringComparer.Ordinal)))
            {
                problems.Add($"{row.Reference}: unknown feature '{feature}' ({string.Join(", ", CliFeatures.All)}).");
            }

            if (row.HasMode("P") && row.Role != "Owner")
            {
                problems.Add($"{row.Reference}: a P case acts as the Owner of its project, the row says {row.Role}.");
            }

            if (row.Role == "Machine" && !row.HasMode("M"))
            {
                problems.Add($"{row.Reference}: the role Machine needs the mode M.");
            }

            if (row.Covers.Count == 0)
            {
                problems.Add($"{row.Reference}: the Covers column is empty.");
            }
        }

        foreach (var section in catalogue.Sections)
        {
            var count = catalogue.Cases.Count(row => row.Section == section);
            if (count != section.Cases)
            {
                problems.Add($"The section {section.Name} has {count} rows, the \"Cases per section\" table says {section.Cases}.");
            }
        }

        if (problems.Count > 0)
        {
            Assert.Fail($"{Catalogue.RelativePath} has {problems.Count} problem(s):\n  {string.Join("\n  ", problems)}");
        }

        await Assert.That(catalogue.Cases.Count).IsGreaterThan(0);
    }

    // Every case file of repository mode is the case of a row, and agrees with it: its id and place, title, priority,
    // role, modes, covers, test and Testiny alias (CatalogueCaseFiles). The files against the tests are CaseFilesTests'.
    [Test]
    public void EveryCaseFile_MatchesItsRow()
    {
        var loaded = Current();
        var problems = new List<string>(CatalogueCaseFiles.Orphans(loaded.Catalogue, loaded.CaseFiles));
        var compared = 0;
        foreach (var row in loaded.Catalogue.Cases)
        {
            if (loaded.CaseFiles.FindById(row.Reference) is not { } file)
            {
                continue;
            }

            compared++;
            var differences = CatalogueCaseFiles.Compare(row, file);
            if (differences.Count > 0)
            {
                problems.Add($"{row} {CaseFiles.LinkPrefix}{file.Path}:\n    {string.Join("\n    ", differences)}");
            }
        }

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of the case files of {CaseFiles.RelativePath} ({compared} with a row) and {Catalogue.RelativePath}:\n  {string.Join("\n  ", problems)}");
        }
    }

    // The gap: the rows whose planned test does not exist yet, with the attributes each one needs.
    [Test]
    public async Task EveryCase_IsAutomated()
    {
        var loaded = Current();
        var missing = loaded.Catalogue.Cases.Where(row => loaded.Find(row) is null).ToList();

        if (missing.Count > 0)
        {
            var builder = new StringBuilder();
            builder.AppendLine($"{missing.Count} of {loaded.Catalogue.Cases.Count} cases of {Catalogue.RelativePath} have no test yet ({loaded.Catalogue.Cases.Count - missing.Count} automated). Each needs the method in the class below, with these attributes and [Covers] that match the Covers column, and a variant row its variant in the class's JSON models (see docs/Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check):");
            foreach (var group in missing.GroupBy(row => $"{row.Section.Folder}/{row.ClassName}"))
            {
                builder.AppendLine($"{group.Key}.cs ({group.First().Section.Name} / {string.Join(", ", group.Select(row => row.SubFolder).Distinct(StringComparer.Ordinal))})");
                foreach (var row in group)
                {
                    var variant = row.Variant is null ? string.Empty : $"; in {row.ClassName}.json under \"{row.Method}\": {{ \"$name\": \"{row.Variant}\", \"$case\": {row.CaseIdLiteral}, … }}";
                    builder.AppendLine($"  {row.Reference} {row.Name}: {string.Join(' ', ExpectedAttributes(row))}; Covers {string.Join(", ", row.Covers)}{variant}");
                }
            }

            Assert.Fail(builder.ToString());
        }

        await Assert.That(missing.Count).IsEqualTo(0);
    }

    // Every test that exists matches its row: its place, [TestCase] (a variant's $case), role, modes, priority, [Covers]
    // (CatalogueCovers; once per method for the rows of its variants) and comment, and a variant its model
    // (CatalogueVariants).
    [Test]
    public async Task EveryAutomatedCase_MatchesItsRow()
    {
        var loaded = Current();
        var mismatches = new List<string>();
        var variantRows = new List<(CatalogueCase Row, FoundTest Test)>();
        var automated = 0;
        foreach (var row in loaded.Catalogue.Cases)
        {
            if (loaded.Find(row) is not { } test)
            {
                continue;
            }

            automated++;
            if (test.Variant is not null)
            {
                variantRows.Add((row, test));
            }

            var differences = Compare(row, test, loaded);
            if (differences.Count > 0)
            {
                mismatches.Add($"{row} {row.Test}:\n    {string.Join("\n    ", differences)}");
            }
        }

        // The method's [Covers] cover its variants together: they are compared with the Covers of its variant rows as one row.
        foreach (var method in variantRows.GroupBy(item => (item.Test.Type, item.Test.Method)))
        {
            var rows = method.Select(item => item.Row).ToList();
            var differences = CompareCovers(CatalogueVariants.OneRow(rows), method.First().Test, loaded);
            if (differences.Count > 0)
            {
                mismatches.Add($"{Short($"{method.Key.Type.FullName}.{method.Key.Method.Name}")}, the Covers of its variant rows {string.Join(", ", rows.Select(row => $"{row.Reference} ({row.Name})"))} as one row:\n    {string.Join("\n    ", differences)}");
            }
        }

        if (mismatches.Count > 0)
        {
            Assert.Fail($"{mismatches.Count} difference(s) between the {automated} automated cases and their rows in {Catalogue.RelativePath}:\n  {string.Join("\n  ", mismatches)}");
        }

        await Assert.That(automated).IsGreaterThanOrEqualTo(0);
    }

    // Every test of Tests/ is planned by a row (by its class and method, a variant by its class, method and variant) and
    // links only the case ids of rows (a Testiny id, or the reference of a row without one); no plain row plans a method
    // with variants; and the JSON models parse, each key a [Test] method of its class, each embedded file next to its
    // class.
    [Test]
    public async Task EveryTest_HasACase()
    {
        var loaded = Current();
        var planned = loaded.Catalogue.Cases.Where(row => row.Variant is null).ToLookup(row => $"{row.ClassFullName}.{row.Method}", StringComparer.Ordinal);
        var found = loaded.Catalogue.Cases.Select(loaded.Find).OfType<FoundTest>().ToList();
        var ids = loaded.Catalogue.Cases.Select(row => row.CaseId).ToHashSet(StringComparer.Ordinal);
        var folders = loaded.Catalogue.Sections.Select(section => section.FolderName).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>(loaded.ModelProblems);

        foreach (var method in loaded.Tests.GroupBy(test => (test.Type, test.Method)))
        {
            var (type, info) = method.Key;
            var name = $"{type.FullName}.{info.Name}";
            var folder = type.Namespace is { } ns && ns.StartsWith(TestsNamespace + ".", StringComparison.Ordinal) ? ns[(TestsNamespace.Length + 1)..] : type.Namespace ?? string.Empty;
            if (!folders.Contains(folder))
            {
                problems.Add($"{Short(name)}: the folder Tests/{folder.Replace('.', '/')} is no section of the catalogue ({string.Join(", ", folders)}).");
            }

            foreach (var id in TestCaseIds(type, info).Where(id => !ids.Contains(id)))
            {
                problems.Add($"{Short(name)}: [TestCase({id})] is the Testiny id of no row (nor the reference of a row without one).");
            }

            foreach (var test in method)
            {
                var isPlanned = found.Any(item => ReferenceEquals(item, test));
                if (test.Variant is { } variant)
                {
                    if (!isPlanned)
                    {
                        problems.Add($"{Short(name)}({variant.Name}): no row of {Catalogue.RelativePath} plans this variant of {variant.Source} (the Test column `{info.Name}({variant.Name})` of a row in the sub-folder of class {type.Name}, or `{type.Name}.{info.Name}({variant.Name})` in another sub-folder of its section).");
                    }

                    if (variant.Case is { } link && !ids.Contains(link.Id))
                    {
                        problems.Add($"{Short(name)}({variant.Name}): \"$case\": {link.Id} is the Testiny id of no row (nor the reference of a row without one).");
                    }
                }
                else if (!planned.Contains(name) && !isPlanned && !loaded.BrokenModels.Contains(type))
                {
                    var rows = loaded.Catalogue.Cases.Where(row => row.Variant is not null && row.ClassFullName == type.FullName && row.Method == info.Name).ToList();
                    problems.Add(rows.Count == 0
                        ? $"{Short(name)}: no row of {Catalogue.RelativePath} plans this test (the Test column of a row in the sub-folder of class {type.Name})."
                        : $"{Short(name)}: the rows {string.Join(", ", rows.Select(row => $"{row.Reference} ({row.Name})"))} plan variants of this test, and the class has no JSON models of {info.Name} ({type.Name}.json, the embedded resource {ScenarioModels.ResourceNameOf(type)}).");
                }
            }
        }

        // A method with variants is one test per variant: a plain row of it would plan a test that does not run.
        foreach (var row in loaded.Catalogue.Cases.Where(row => row.Variant is null))
        {
            var variants = loaded.Tests.Where(test => test.Variant is not null && test.Type.FullName == row.ClassFullName && test.Method.Name == row.Method).Select(test => test.Variant!.Name).ToList();
            if (variants.Count > 0)
            {
                problems.Add($"{row.Reference}: the Test cell `{row.Method}` plans a method with variants ({string.Join(", ", variants)}); a row plans one of them, `{row.Method}(<variant>)`.");
            }
        }

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of the tests of Tests/ and their JSON models with the catalogue:\n  {string.Join("\n  ", problems)}");
        }

        await Assert.That(loaded.Tests.Count).IsGreaterThanOrEqualTo(0);
    }

    // The attributes a row asks for, as a test writes them; a variant row's method takes its variants from JsonModels.Read
    // and has no [TestCase] (its variant has "$case"). A row without a Testiny id is linked by its reference.
    public static IReadOnlyList<string> ExpectedAttributes(CatalogueCase row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var attributes = new List<string> { "[Test]", row.Variant is null ? $"[TestCase({row.CaseIdLiteral})]" : "[MethodDataSource(…)]" };
        if (row.Priority == "Elementary")
        {
            attributes.Add("[Elementary]");
        }

        attributes.Add(row.Role == "Machine" ? "[MachineOnly]" : $"[UserRole(Role.{row.Role})]");
        if (row.HasMode("F"))
        {
            attributes.Add("[FreshSignIn]");
        }

        if (row.HasMode("T"))
        {
            attributes.Add("[Terminal]");
        }

        if (row.HasMode("P"))
        {
            attributes.Add("[DisposableProject]");
        }

        attributes.AddRange(row.Features.Select(feature => $"[RequiresFeature(CliFeatures.{feature})]"));
        return attributes;
    }

    private static List<string> Compare(CatalogueCase row, FoundTest test, Loaded loaded)
    {
        var differences = new List<string>();
        var type = test.Type;
        var method = test.Method;

        if (type.FullName != row.ClassFullName)
        {
            differences.Add($"place: the class is {type.FullName}, the row's sub-folder plans {row.ClassFullName} (Tests/{row.Section.FolderName}/{row.ClassName}.cs).");
        }

        if (method.GetCustomAttribute<TestAttribute>() is null)
        {
            differences.Add("[Test] is missing.");
        }

        var ids = TestCaseIds(type, method);
        if (test.Variant is { } variant)
        {
            differences.AddRange(CatalogueVariants.Compare(row, variant, method, ids));
        }
        else if (ids.Count != 1 || ids[0] != row.CaseId)
        {
            differences.Add(ids.Count == 0 ? $"[TestCase({row.CaseIdLiteral})] is missing." : $"[TestCase] links {string.Join(", ", ids)}, the row's {row.CaseIdName} is {row.CaseId}.");
        }

        var machineOnly = Has<MachineOnlyAttribute>(type, method);
        var role = UserRoleAttribute.Of(type, method.Name);
        if (row.Role == "Machine")
        {
            if (!machineOnly)
            {
                differences.Add("role Machine: [MachineOnly] is missing.");
            }

            if (role != Role.Any)
            {
                differences.Add($"role Machine: the test has [UserRole(Role.{role})], a machine case leases no user.");
            }
        }
        else if (RoleOf.TryGetValue(row.Role, out var expected))
        {
            if (role != expected)
            {
                differences.Add($"role {row.Role}: the test acts as Role.{role}; give it [UserRole(Role.{expected})].");
            }

            if (machineOnly)
            {
                differences.Add($"role {row.Role}: [MachineOnly] leases no user; only a Machine case has it (a machine run of a user case is AsMachine).");
            }
        }

        Mode(differences, row, "F", Has<FreshSignInAttribute>(type, method), "[FreshSignIn]");
        Mode(differences, row, "T", Has<TerminalAttribute>(type, method), "[Terminal]");
        Mode(differences, row, "P", Has<DisposableProjectAttribute>(type, method), "[DisposableProject]");

        var features = type.GetCustomAttributes<RequiresFeatureAttribute>(inherit: true).Concat(method.GetCustomAttributes<RequiresFeatureAttribute>()).Select(attribute => attribute.Feature).Distinct(StringComparer.Ordinal).ToList();
        foreach (var feature in row.Features.Except(features, StringComparer.Ordinal))
        {
            differences.Add($"mode X:{feature}: [RequiresFeature(CliFeatures.{feature})] is missing.");
        }

        foreach (var feature in features.Except(row.Features, StringComparer.Ordinal))
        {
            differences.Add($"[RequiresFeature(\"{feature}\")]: the row has no mode X:{feature}.");
        }

        var elementary = Has<ElementaryAttribute>(type, method);
        if (row.Priority == "Elementary" && !elementary)
        {
            differences.Add("priority Elementary: [Elementary] is missing.");
        }
        else if (row.Priority != "Elementary" && elementary)
        {
            differences.Add($"[Elementary]: the row's priority is {row.Priority}.");
        }

        // The Covers of a variant row are compared once for its method (EveryAutomatedCase_MatchesItsRow).
        if (test.Variant is null)
        {
            differences.AddRange(CompareCovers(row, test, loaded));
        }

        if (loaded.Root is { } root)
        {
            var folder = loaded.FileSystem.Path.Combine(root, TestsFolder, row.Section.FolderName);
            var file = loaded.FileSystem.Path.Combine(folder, row.ClassName + ".cs");
            if (!loaded.FileSystem.File.Exists(file))
            {
                differences.Add($"place: {TestsFolder}/{row.Section.FolderName}/{row.ClassName}.cs does not exist.");
            }

            if (test.Variant is not null && !loaded.FileSystem.File.Exists(loaded.FileSystem.Path.ChangeExtension(file, ".json")))
            {
                differences.Add($"place: {TestsFolder}/{row.Section.FolderName}/{row.ClassName}.json does not exist (the JSON models next to the class).");
            }

            var marker = $"// {row.Reference}:";
            var sources = loaded.FileSystem.Directory.Exists(folder)
                ? loaded.FileSystem.Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
                : [];
            if (!sources.Any(source => loaded.FileSystem.File.ReadAllText(source).Contains(marker, StringComparison.Ordinal)))
            {
                differences.Add($"comment: no \"{marker} {row.Title}\" above the test in {TestsFolder}/{row.Section.FolderName}/.");
            }
        }

        return differences;
    }

    // The [Covers] of the test (method and class) against the Covers column, after the coverage test's resolution
    // (CatalogueCovers has the rules).
    private static IReadOnlyList<string> CompareCovers(CatalogueCase row, FoundTest test, Loaded loaded)
    {
        if (loaded.Model is not { } model)
        {
            return [];
        }

        var usages = loaded.Usages.Where(usage => usage.TestClass == test.Type && (usage.Method is null || usage.Method == test.Method));
        return CatalogueCovers.Compare(row, [.. usages.Select(model.Resolve)]);
    }

    private static void Mode(List<string> differences, CatalogueCase row, string mode, bool has, string attribute)
    {
        if (row.HasMode(mode) && !has)
        {
            differences.Add($"mode {mode}: {attribute} is missing.");
        }
        else if (!row.HasMode(mode) && has)
        {
            differences.Add($"{attribute}: the row has no mode {mode}.");
        }
    }

    private static bool Has<TAttribute>(Type type, MethodInfo method)
        where TAttribute : Attribute
    {
        return method.GetCustomAttribute<TAttribute>() is not null || type.GetCustomAttribute<TAttribute>(inherit: true) is not null;
    }

    private static IReadOnlyList<string> TestCaseIds(Type type, MethodInfo method)
    {
        return [.. method.GetCustomAttributes<TestCaseAttribute>().Concat(type.GetCustomAttributes<TestCaseAttribute>(inherit: true)).Select(attribute => attribute.Id).Distinct(StringComparer.Ordinal)];
    }

    private static string Short(string name)
    {
        return name.StartsWith(TestsNamespace + ".", StringComparison.Ordinal) ? "Tests." + name[(TestsNamespace.Length + 1)..] : name;
    }

    private static Loaded Current()
    {
        if (Shared.Value.SkipReason is { } reason)
        {
            Skip.Test(reason);
        }

        return Shared.Value;
    }

    private static Loaded Load()
    {
        var fileSystem = new FileSystem();
        var root = RepositoryRoot.Find(fileSystem);
        if (root is null)
        {
            return Loaded.Skipped($"The test assembly runs outside the repository (no {RepositoryRoot.SolutionFile} above {AppContext.BaseDirectory}), so {Catalogue.RelativePath} is not at hand.");
        }

        var path = fileSystem.Path.Combine(root, Catalogue.RelativePath);
        if (!fileSystem.File.Exists(path))
        {
            return Loaded.Skipped($"{path} does not exist.");
        }

        var catalogue = Catalogue.Parse(fileSystem.File.ReadAllText(path));
        var caseFiles = RepositoryCases.Load(CaseFiles.Folder(fileSystem, root), fileSystem);
        var model = CoverageContext.Unavailable() is null ? CoverageContext.Current.Model : null;
        var usages = model is null ? CoversUsage.Read(typeof(CatalogueTests).Assembly) : CoverageContext.Current.Usages;
        var assembly = typeof(CatalogueTests).Assembly;
        var tests = new List<FoundTest>();
        var problems = new List<string>();
        var broken = new HashSet<Type>();
        foreach (var type in assembly.GetTypes().Where(type => type.Namespace is { } ns && ns.StartsWith(TestsNamespace + ".", StringComparison.Ordinal) && !type.IsAbstract))
        {
            var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttribute<TestAttribute>() is not null)
                .ToList();
            var models = ModelsOf(type, methods, problems, broken);
            foreach (var method in methods)
            {
                var variants = models?.VariantsOf(method.Name) ?? [];
                if (variants.Count == 0)
                {
                    tests.Add(new FoundTest(type, method, null));
                }
                else
                {
                    tests.AddRange(variants.Select(variant => new FoundTest(type, method, variant)));
                }
            }
        }

        // An embedded file of models whose class does not exist: a folder that does not follow the namespace, or a class
        // renamed without its file.
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(TestsNamespace + ".", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            if (assembly.GetType(resource[..^".json".Length]) is null)
            {
                problems.Add($"{Short(resource)}: the embedded JSON models of no class (a class's models are <Class>.json next to <Class>.cs, in the folder of its namespace).");
            }
        }

        return new Loaded(null, root, catalogue, caseFiles, model, usages, tests, problems, broken, fileSystem);
    }

    // The JSON models of a class of Tests/: null without them, and for a file that does not parse (its problems go to
    // EveryTest_HasACase, and its variants are not found); a key of the file that is no [Test] method of the class is a
    // problem too.
    private static ScenarioModelFile? ModelsOf(Type type, IReadOnlyList<MethodInfo> methods, List<string> problems, HashSet<Type> broken)
    {
        ScenarioModelFile? models;
        try
        {
            models = ScenarioModels.Find(type);
        }
        catch (ScenarioModelException exception)
        {
            problems.AddRange(exception.Problems.Select(problem => $"{Short(type.FullName ?? type.Name)}: {problem}"));
            broken.Add(type);
            return null;
        }

        foreach (var key in models?.Methods.Where(key => !methods.Any(method => method.Name == key)) ?? [])
        {
            problems.Add($"{Short(type.FullName ?? type.Name)}: {models!.Source}: {key} is not a public [Test] method of the class.");
        }

        return models;
    }

    // A test of Tests/: a [Test] method, or one variant of a method with JSON models.
    private sealed record FoundTest(Type Type, MethodInfo Method, ScenarioVariant? Variant);

    private sealed record Loaded(
        string? SkipReason,
        string? Root,
        Catalogue Catalogue,
        RepositoryCaseCatalog CaseFiles,
        CoverageModel? Model,
        IReadOnlyList<CoversUsage> Usages,
        IReadOnlyList<FoundTest> Tests,
        IReadOnlyList<string> ModelProblems,
        IReadOnlySet<Type> BrokenModels,
        IFileSystem FileSystem)
    {
        public static Loaded Skipped(string reason) => new(reason, null, Catalogue.Parse(string.Empty), RepositoryCaseCatalog.Empty(string.Empty), null, [], [], [], new HashSet<Type>(), new FileSystem());

        // The test of a row: the method (and the row's variant of it) in the planned class, else in a class of that name
        // elsewhere under Tests/ (a misplaced class is a mismatch, not a missing test).
        public FoundTest? Find(CatalogueCase row)
        {
            return Tests.FirstOrDefault(test => test.Type.FullName == row.ClassFullName && Matches(test, row))
                ?? Tests.FirstOrDefault(test => test.Type.Name == row.ClassName && Matches(test, row));
        }

        private static bool Matches(FoundTest test, CatalogueCase row)
        {
            return test.Method.Name == row.Method && string.Equals(test.Variant?.Name, row.Variant, StringComparison.Ordinal);
        }
    }
}
