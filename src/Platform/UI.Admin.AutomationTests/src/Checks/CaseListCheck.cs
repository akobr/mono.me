using System.IO.Abstractions;
using System.Reflection;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.AutomationTests.Narration;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The list of the cases (docs/Platform/UI.Admin.AutomationTests/test-cases.md) against the tests of the assembly. The list
// repeats what the code says, so that it reads without the code: the method of each case with the variant of its model, and
// the reason of each test that has none. Reports:
//   - a test of a case, or a variant of one, that has no row, and a row that names another test or variant than the code;
//   - in "Tests without an input model", a test with [NoInputModel] that is missing or has another reason there, and a
//     row of a test that has none;
//   - a row that is there twice, as a merge may leave it.
// The rows are the ones of the tables: "| <reference> | <id> | … | `<Method>(<variant>)` |" below the heading of a class,
// "### <title> (`<Class>`)", and "| <reference> | <id> | `<Class>.<Method>` | <reason> |" below the heading of the exceptions.
public static partial class CaseListCheck
{
    public const string RelativePath = "docs/Platform/UI.Admin.AutomationTests/test-cases.md";

    private const string Exceptions = "## Tests without an input model";

    // The list of the repository that holds the test assembly; null outside a repository, where it is not at hand.
    public static IReadOnlyList<string>? CheckRepository(IFileSystem fileSystem, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(assembly);

        return NarrationTests.FindRepository(fileSystem) is { } repository
            ? Problems(fileSystem.File.ReadAllText(fileSystem.Path.Combine(repository, RelativePath)), TestsOf(assembly))
            : null;
    }

    public static IReadOnlyList<string> Problems(string markdown, IReadOnlyList<ListedCase> tests)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(tests);

        var (cases, exceptions) = Parse(markdown);
        return
        [
            .. Differences(
                cases,
                tests,
                test => test.Test,
                "is not in the list of its section",
                "is in the list of its section, but the case has no such test"),
            .. Differences(
                exceptions,
                [.. tests.Where(test => test.Reason is not null)],
                test => $"{test.Test}: {test.Reason}",
                "has [NoInputModel], but is not in \"Tests without an input model\"",
                "is in \"Tests without an input model\", but no [NoInputModel] says so"),
        ];
    }

    // Every [Test] method of the assembly that links a case, one per variant of its model. A model file that does not parse
    // is a problem of ScenarioModelsCheck; its tests count without variants here.
    internal static IReadOnlyList<ListedCase> TestsOf(Assembly assembly)
    {
        var tests = new List<ListedCase>();
        foreach (var type in assembly.GetTypes().OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.IsDefined(typeof(TestAttribute), inherit: true))
                .OrderBy(method => method.Name, StringComparer.Ordinal)
                .ToList();
            if (methods.Count == 0)
            {
                continue;
            }

            var models = FindModels(type);
            foreach (var method in methods)
            {
                var links = method.GetCustomAttributes<TestCaseAttribute>(inherit: true).Concat(type.GetCustomAttributes<TestCaseAttribute>(inherit: true)).Select(link => link.Id).ToList();
                var reason = method.GetCustomAttribute<NoInputModelAttribute>()?.Reason;
                if (models is null || !models.Methods.Contains(method.Name, StringComparer.Ordinal))
                {
                    tests.AddRange(links.Select(id => new ListedCase(id, $"{type.Name}.{method.Name}", reason)));
                    continue;
                }

                tests.AddRange(models.VariantsOf(method.Name).SelectMany(variant =>
                    (variant.Case is { } own ? [own.Id] : links).Select(id => new ListedCase(id, $"{type.Name}.{variant.DisplayName}", reason))));
            }
        }

        return tests;
    }

    private static ScenarioModelFile? FindModels(Type type)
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

    private static (IReadOnlyList<ListedCase> Cases, IReadOnlyList<ListedCase> Exceptions) Parse(string markdown)
    {
        var cases = new List<ListedCase>();
        var exceptions = new List<ListedCase>();
        string? testClass = null;
        var inExceptions = false;
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd()))
        {
            if (line.StartsWith('#'))
            {
                inExceptions = string.Equals(line, Exceptions, StringComparison.Ordinal);
                testClass = ClassHeading().Match(line) is { Success: true } heading ? heading.Groups["class"].Value : null;
            }
            else if (inExceptions && ExceptionRow().Match(line) is { Success: true } exception)
            {
                exceptions.Add(new ListedCase(exception.Groups["id"].Value, exception.Groups["test"].Value, exception.Groups["reason"].Value));
            }
            else if (testClass is not null && CaseRow().Match(line) is { Success: true } row)
            {
                cases.Add(new ListedCase(row.Groups["id"].Value, $"{testClass}.{row.Groups["test"].Value}"));
            }
        }

        return (cases, exceptions);
    }

    // What only one of the two has, and what the list has twice; text: what the row of a test says. A case may have several
    // tests, so a row is compared with its text and not by the id alone.
    private static IEnumerable<string> Differences(IReadOnlyList<ListedCase> listed, IReadOnlyList<ListedCase> tests, Func<ListedCase, string> text, string missing, string stale)
    {
        var rows = listed.Select(Row).ToList();
        var expected = tests.Select(Row).ToList();
        return
        [
            .. expected.Except(rows, StringComparer.Ordinal).Select(row => $"{row} {missing}"),
            .. rows.Except(expected, StringComparer.Ordinal).Select(row => $"{row} {stale}"),
            .. rows.GroupBy(row => row, StringComparer.Ordinal).Where(row => row.Count() > 1).Select(row => $"{row.Key} is in the list {row.Count()} times"),
        ];

        string Row(ListedCase row) => $"case {row.Id}: {text(row)}";
    }

    [GeneratedRegex(@"^### .+ \(`(?<class>\w+)`\)$")]
    private static partial Regex ClassHeading();

    [GeneratedRegex(@"^\| *[A-Z]+-[A-Z]+-\d+ *\| *(?<id>[\w-]+) *\|.*\| *`(?<test>[^`]+)` *\|$")]
    private static partial Regex CaseRow();

    [GeneratedRegex(@"^\| *[A-Z]+-[A-Z]+-\d+ *\| *(?<id>[\w-]+) *\| *`(?<test>[^`]+)` *\| *(?<reason>.*?) *\|$")]
    private static partial Regex ExceptionRow();
}
