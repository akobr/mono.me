using System.IO.Abstractions;
using System.Reflection;
using _42.Testing.UI.Automation.Reporting.Repository;

namespace _42.Platform.Journeys.AutomationTests.Checks;

// The case files of the journeys: docs/Platform/Journeys.AutomationTests/cases/<folder of Tests>/<class>/<id>.md in the
// repository, copied to cases/ next to the test assembly (Reporting:Repository:CasesPath), with their index
// test-cases.md, and the journeys as RepositoryCases.Validate sees them: every [Test] method of a class of Tests/.
public static class CaseFiles
{
    public const string SolutionFile = "42.mono.slnx";

    // The cases folder in the repository.
    public const string RelativePath = "docs/Platform/Journeys.AutomationTests/cases";

    // The index of the cases in the repository; it links each case file as cases/<path>.
    public const string IndexPath = "docs/Platform/Journeys.AutomationTests/test-cases.md";

    // The copy next to the test assembly.
    public const string OutputFolder = "cases";

    // The namespace of the folder Tests/.
    public const string TestsNamespace = "_42.Platform.Journeys.AutomationTests.Tests";

    // The repository the tests were built in: the first folder above the test assembly that holds 42.mono.slnx; null when
    // the assembly runs from a copy outside it.
    public static string? RepositoryRoot(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        for (var directory = AppContext.BaseDirectory; !string.IsNullOrEmpty(directory); directory = fileSystem.Path.GetDirectoryName(directory))
        {
            if (fileSystem.File.Exists(fileSystem.Path.Combine(directory, SolutionFile)))
            {
                return directory;
            }
        }

        return null;
    }

    // The cases folder: the repository's when the assembly runs in it, else the copy next to the assembly.
    public static string Folder(IFileSystem fileSystem, string? root)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return root is null
            ? fileSystem.Path.Combine(AppContext.BaseDirectory, OutputFolder)
            : fileSystem.Path.Combine(root, RelativePath.Replace('/', fileSystem.Path.DirectorySeparatorChar));
    }

    // The journeys of the assembly's Tests/: every [Test] method of a class of TestClasses.
    public static IReadOnlyList<RepositoryTest> Tests(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return TestClasses(assembly)
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttribute<TestAttribute>() is not null)
                .OrderBy(method => method.Name, StringComparer.Ordinal)
                .Select(method => RepositoryTest.Of(type, method, TestsNamespace)))
            .ToList();
    }

    // The classes of Tests/ with a [Test] method, declared or inherited: in a folder of Tests/, or in Tests/ itself.
    public static IReadOnlyList<Type> TestClasses(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsNested && IsBelowTests(type.Namespace))
            .Where(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(method => method.GetCustomAttribute<TestAttribute>() is not null))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
    }

    // Whether a namespace is the one of Tests/ or of a folder below it.
    public static bool IsBelowTests(string? ns)
    {
        return ns is not null
            && (string.Equals(ns, TestsNamespace, StringComparison.Ordinal) || ns.StartsWith(TestsNamespace + ".", StringComparison.Ordinal));
    }
}
