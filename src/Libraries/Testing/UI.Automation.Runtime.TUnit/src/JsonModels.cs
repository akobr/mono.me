using System.Reflection;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// The variants of a test from the JSON models of its class (<Class>.json embedded next to <Class>.cs, see ScenarioModels)
// as TUnit's data rows. A test takes them through [MethodDataSource] and a one-line static method of its class:
//
//     public static IEnumerable<TestDataRow<SchemaRestoreModel>> Kinds()
//         => JsonModels.Read<SchemaRestoreModel>(typeof(SchemaRestoreTests), nameof(Schema_Restore));
//
// Read checks everything before it returns, so that TUnit turns any problem into one failed test named after the
// method, with every problem in its message: the resource exists, the file parses, every key of the file is a public
// [Test] method of the class and the method has a key, neither the method nor its class (nor the assembly) has a
// [DisplayName], which would replace the names of the variants, and every variant binds to TModel. TUnit calls the
// source once per process and passes the instance it yielded to the test, so a model must not change.
public static class JsonModels
{
    // One row per variant of the method: DisplayName "<method>(<$name>)", Categories from $labels, Skip from $skip.
    public static IReadOnlyList<TestDataRow<TModel>> Read<TModel>(Type testClass, string method)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);

        var source = $"{testClass.Name}.json";
        var problems = new List<string>();
        ScenarioModelFile? file = null;
        try
        {
            file = ScenarioModels.Find(testClass);
            if (file is null)
            {
                problems.Add(DescribeMissingResource(testClass));
            }
        }
        catch (ScenarioModelException exception)
        {
            problems.AddRange(exception.Problems);
        }

        if (FindDisplayNameFormatter(testClass, method) is { } where)
        {
            problems.Add($"{source}: {method}: [DisplayName] on {where} replaces the names of its variants; a test with JSON models is named by their $name.");
        }

        var rows = new List<TestDataRow<TModel>>();
        if (file is not null)
        {
            foreach (var key in file.Methods.Where(key => !IsTest(testClass, key)))
            {
                problems.Add($"{source}: {key} is not a public [Test] method of {testClass.FullName}.");
            }

            if (!file.Methods.Contains(method, StringComparer.Ordinal))
            {
                problems.Add($"{source}: the file has no key {method}; its variants go in \"{method}\": [ {{ \"$name\": \"…\", … }} ], or with shared keys in \"{method}\": {{ \"$shared\": {{ … }}, \"$variants\": [ … ] }}.");
            }

            foreach (var variant in file.VariantsOf(method))
            {
                try
                {
                    rows.Add(new TestDataRow<TModel>(
                        variant.Bind<TModel>(),
                        DisplayName: variant.DisplayName,
                        Skip: variant.Skip,
                        Categories: variant.Labels.Count == 0 ? null : [.. variant.Labels]));
                }
                catch (ScenarioModelException exception)
                {
                    problems.AddRange(exception.Problems);
                }
            }
        }

        if (problems.Count > 0)
        {
            throw new ScenarioModelException(problems);
        }

        return rows;
    }

    // A public [Test] method of the name, declared by the class or a base class.
    internal static bool IsTest(Type testClass, string method)
    {
        return testClass.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Any(candidate => string.Equals(candidate.Name, method, StringComparison.Ordinal) && candidate.IsDefined(typeof(BaseTestAttribute), inherit: true));
    }

    // Where [DisplayName], or another display name formatter of TUnit, would name the method's tests instead of their
    // rows: on a method of the name, on the class (TUnit names every test of the class by it) or on the assembly; null
    // without one.
    internal static string? FindDisplayNameFormatter(Type testClass, string method)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var formatter = typeof(DisplayNameFormatterAttribute);
        if (testClass.GetMethods(flags).Any(candidate => string.Equals(candidate.Name, method, StringComparison.Ordinal) && candidate.IsDefined(formatter, inherit: true)))
        {
            return "the method";
        }

        if (testClass.IsDefined(formatter, inherit: true))
        {
            return $"the class {testClass.Name}";
        }

        return testClass.Assembly.IsDefined(formatter) ? $"the assembly {testClass.Assembly.GetName().Name}" : null;
    }

    // The expected resource, the resources of the assembly that look like the class's file in another folder (or embedded
    // with DependentUpon, which names it after the first type of the .cs file and drops .json), and the project item.
    private static string DescribeMissingResource(Type testClass)
    {
        var expected = ScenarioModels.ResourceNameOf(testClass);
        var assembly = testClass.Assembly;
        var near = assembly.IsDynamic
            ? []
            : assembly.GetManifestResourceNames()
                .Where(name => name.EndsWith($".{testClass.Name}.json", StringComparison.Ordinal) || name.EndsWith($".{testClass.Name}", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .ToArray();
        var found = near.Length == 0
            ? string.Empty
            : $" It has {string.Join(", ", near)}, whose name does not follow the namespace of the class.";

        return $"{testClass.Name}.json: the assembly {assembly.GetName().Name} has no resource {expected}, the JSON models of {testClass.FullName}.{found}"
            + $" Put {testClass.Name}.json next to {testClass.Name}.cs, in the folder of the class's namespace, and embed it without DependentUpon:"
            + " <EmbeddedResource Include=\"Tests\\**\\*.json\" /> in the project.";
    }
}
