using System.Reflection;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// A test as the check of the case files sees it (RepositoryCases.Validate), whatever its engine: the folder of its class
// below the suite's Tests/ ('/'-separated, e.g. Schemas; empty for a class at the top), the class's name, the method,
// the name of its variant (the $name of a JSON model; null for a plain test) and its case links (the [TestCase] of the
// method and the class, or the variant's $case). Name is how the key test of a case file names it.
public sealed record RepositoryTest(string Folder, string Class, string Method, string? Variant, IReadOnlyList<TestCaseLink> Cases)
{
    // <Class>.<Method>, or <Class>.<Method>(<Variant>) for a variant, e.g. SchemaRestoreTests.Schema_Restore(type).
    public string Name => Variant is null ? $"{Class}.{Method}" : $"{Class}.{Method}({Variant})";

    // The folder of its case files below the cases folder: <Folder>/<Class>, e.g. Schemas/SchemaRestoreTests.
    public string CaseFolder => Folder.Length == 0 ? Class : $"{Folder}/{Class}";

    // A test of a class in the namespace of the suite's tests (e.g. _42.Platform.Cli.AutomationTests.Tests, the
    // namespace of Tests/): its folder is the rest of the class's namespace with '/' for '.', or empty for a class of
    // another namespace. cases null reads the [TestCase] of the method and the class (a variant passes its $case).
    public static RepositoryTest Of(Type testClass, MethodInfo method, string testsNamespace, string? variant = null, IEnumerable<TestCaseLink>? cases = null)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(testsNamespace);

        var links = cases?.ToArray() ?? method.GetCustomAttributes<TestCaseAttribute>(inherit: true)
            .Concat(testClass.GetCustomAttributes<TestCaseAttribute>(inherit: true))
            .Select(attribute => attribute.ToLink())
            .Distinct()
            .ToArray();
        return new RepositoryTest(FolderOf(testClass, testsNamespace), testClass.Name, method.Name, variant, links);
    }

    // The rest of the class's namespace below testsNamespace, '/'-separated; empty for a class outside it.
    public static string FolderOf(Type testClass, string testsNamespace)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ArgumentNullException.ThrowIfNull(testsNamespace);

        var ns = testClass.Namespace ?? string.Empty;
        var prefix = testsNamespace.TrimEnd('.') + ".";
        return ns.StartsWith(prefix, StringComparison.Ordinal) ? ns[prefix.Length..].Replace('.', '/') : string.Empty;
    }

    // Whether the test links the case: one of its links meant for the system (no system, or that one) is the case's id
    // or one of its aliases.
    public bool Links(RepositoryCase testCase, string system = RepositoryProvider.SystemName)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(system);

        return Cases.Any(link => link.AppliesTo(system) && testCase.IsNamedBy(link.Id));
    }
}
