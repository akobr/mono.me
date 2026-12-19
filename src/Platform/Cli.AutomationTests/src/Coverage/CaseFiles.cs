using System.IO.Abstractions;
using System.Reflection;
using _42.Testing.UI.Automation.Reporting.Repository;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// The case files of the suite's repository mode: docs/Platform/Cli.AutomationTests/cases/<folder of Tests>/<class>/<id>.md
// in the repository, copied to cases/ next to the test assembly (Reporting:Repository:CasesPath), and the suite's tests
// as RepositoryCases.Validate sees them: every [Test] method of a class of Tests/, one test per variant for a method
// with JSON models (its links the variant's $case), and the [TestCase] of the method and its class for the others.
public static class CaseFiles
{
    // The cases folder in the repository.
    public const string RelativePath = "docs/Platform/Cli.AutomationTests/cases";

    // The copy next to the test assembly.
    public const string OutputFolder = "cases";

    // The prefix of a row's link to its case file in the catalogue (test-cases.md is next to the cases folder).
    public const string LinkPrefix = "cases/";

    // The cases folder: the repository's when the assembly runs in it, else the copy next to the assembly.
    public static string Folder(IFileSystem fileSystem, string? root)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return root is null
            ? fileSystem.Path.Combine(AppContext.BaseDirectory, OutputFolder)
            : fileSystem.Path.Combine(root, RelativePath.Replace('/', fileSystem.Path.DirectorySeparatorChar));
    }

    // The link of a row to its case file, as the catalogue writes it: cases/<folder of Tests>/<class>/<reference>.md.
    public static string LinkOf(CatalogueCase row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LinkPrefix + row.CaseFilePath;
    }

    // The tests of the assembly's Tests/ for the check of the case files. A class whose JSON models do not parse has its
    // methods as plain tests here; the catalogue check reports the models' problems.
    public static IReadOnlyList<RepositoryTest> Tests(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var tests = new List<RepositoryTest>();
        var types = assembly.GetTypes()
            .Where(type => type.Namespace is { } ns && ns.StartsWith(CatalogueTests.TestsNamespace + ".", StringComparison.Ordinal) && !type.IsAbstract)
            .OrderBy(type => type.FullName, StringComparer.Ordinal);
        foreach (var type in types)
        {
            var models = ModelsOf(type);
            var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttribute<TestAttribute>() is not null)
                .OrderBy(method => method.Name, StringComparer.Ordinal);
            foreach (var method in methods)
            {
                var variants = models?.VariantsOf(method.Name) ?? [];
                if (variants.Count == 0)
                {
                    tests.Add(RepositoryTest.Of(type, method, CatalogueTests.TestsNamespace));
                    continue;
                }

                tests.AddRange(variants.Select(variant => RepositoryTest.Of(type, method, CatalogueTests.TestsNamespace, variant.Name, variant.Case is { } link ? [link] : [])));
            }
        }

        return tests;
    }

    private static ScenarioModelFile? ModelsOf(Type type)
    {
        try
        {
            return ScenarioModels.Find(type);
        }
        catch (ScenarioModelException)
        {
            return null;
        }
    }
}
