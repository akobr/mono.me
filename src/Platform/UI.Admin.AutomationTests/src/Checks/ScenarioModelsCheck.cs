using System.Collections;
using System.Reflection;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The JSON models of the admin UI tests (<Class>.json next to <Class>.cs, embedded by Tests\**\*.json, ScenarioModels)
// against the tests that read them. The suite's tools read the models from the sources (TestNarration, RecordingSelector),
// the tests read them through JsonModels.Read when TUnit builds them; a mistake between the two shows in neither until a
// run against a target, because TUnit gives a test whose data source throws no category, so a run with a category filter
// leaves it out, and the tools read the method as a test without variants. Reports:
//   - an embedded .json that is no class of the assembly, so no test reads it;
//   - every problem of a file that does not parse (ScenarioModelException);
//   - a key that is no public [Test] method of the class with [MethodDataSource];
//   - a method that does not take its model as its only parameter, and a variant that does not bind to it;
//   - a label that is a category of the suite (PlatformCategories): the suite acts on these categories, and the source
//     gives them to the whole method, so a variant labelled PhoneOnly would be selected for the desktop, skipped there
//     and never recorded (the CLI suite has the same rule, CatalogueVariants);
//   - a [Test] method whose data source returns TestDataRow<…> and throws: JsonModels.Read throws when the file or the
//     method's key is missing, and no other check finds it, so the check calls these data sources.
public static class ScenarioModelsCheck
{
    // The categories the admin UI suite acts on, the constants of PlatformCategories.
    public static readonly IReadOnlyList<string> SuiteCategories =
    [
        .. typeof(PlatformCategories).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!),
    ];

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // Every model file embedded in the assembly, and every [Test] method of the assembly whose data source returns
    // TestDataRow<…>; in the order of the types' full names.
    public static IReadOnlyList<string> Problems(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var types = assembly.GetTypes().OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();
        return
        [
            .. UnreadResources(assembly.GetName().Name ?? assembly.FullName ?? "?", assembly.GetManifestResourceNames(), types),
            .. types.SelectMany(type => ProblemsOf(type, ScenarioModels.Find)),
        ];
    }

    // One file against its test class: its keys, the parameter of each method and the variants' models and labels.
    public static IReadOnlyList<string> Problems(Type testClass, ScenarioModelFile models)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ArgumentNullException.ThrowIfNull(models);

        var problems = new List<string>();
        foreach (var key in models.Methods)
        {
            var candidates = testClass.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(method => string.Equals(method.Name, key, StringComparison.Ordinal) && IsTest(method))
                .ToList();
            if (candidates.Count == 0)
            {
                // The words of JsonModels.Read, which says the same when the test runs.
                problems.Add($"{models.Source}: {key} is not a public [Test] method of {testClass.FullName}.");
                continue;
            }

            var method = candidates[0];
            if (!method.IsDefined(typeof(MethodDataSourceAttribute), inherit: true))
            {
                problems.Add($"{models.Source}: {key} has no [MethodDataSource]; a test with JSON models takes its variants from JsonModels.Read.");
            }

            var parameters = method.GetParameters();
            if (parameters.Length != 1)
            {
                problems.Add($"{models.Source}: {key} takes {parameters.Length} parameters; a test with JSON models takes its model as its only parameter.");
            }

            foreach (var variant in models.VariantsOf(key))
            {
                if (parameters.Length == 1)
                {
                    try
                    {
                        _ = variant.Bind(parameters[0].ParameterType);
                    }
                    catch (ScenarioModelException exception)
                    {
                        problems.AddRange(exception.Problems);
                    }
                }

                foreach (var label in variant.Labels.Where(IsSuiteCategory))
                {
                    problems.Add($"{variant.Source}: {variant.Method}[{variant.Index}] ({variant.Name}): $labels: \"{label}\" is a category of the admin UI suite ({string.Join(", ", SuiteCategories)}), which the suite acts on; the method's attributes give it to all its variants, so the test takes it as an attribute or as a method of its own.");
                }
            }
        }

        return problems;
    }

    // Whether the suite acts on the label as a category; compared without case, like the library's reserved labels.
    public static bool IsSuiteCategory(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        return SuiteCategories.Contains(label, StringComparer.OrdinalIgnoreCase);
    }

    // The embedded .json resources that are no model file of a type, in ordinal order.
    internal static IEnumerable<string> UnreadResources(string assembly, IEnumerable<string> resources, IEnumerable<Type> types)
    {
        var names = types.Select(ScenarioModels.ResourceNameOf).ToHashSet(StringComparer.Ordinal);
        return resources
            .Where(name => name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !names.Contains(name))
            .Order(StringComparer.Ordinal)
            .Select(name => $"{name} is embedded, but the assembly {assembly} has no class {name[..^".json".Length]}, so no test reads it; a model file is <Class>.json next to <Class>.cs, in the folder of the class's namespace.");
    }

    // The problems of one type: its model file from find (ScenarioModels.Find), and the data sources of its [Test]
    // methods. A problem the file's own check found is not repeated as a failure of a data source that reads the file.
    internal static IReadOnlyList<string> ProblemsOf(Type type, Func<Type, ScenarioModelFile?> find)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(find);

        var problems = new List<string>();
        try
        {
            if (find(type) is { } models)
            {
                problems.AddRange(Problems(type, models));
            }
        }
        catch (ScenarioModelException exception)
        {
            problems.AddRange(exception.Problems);
        }

        var reported = problems.ToList();
        foreach (var method in type.GetMethods(Declared).Where(IsTest).OrderBy(method => method.Name, StringComparer.Ordinal))
        {
            problems.AddRange(DataSourceProblems(method).Where(problem => !reported.Any(known => problem.EndsWith(known, StringComparison.Ordinal))));
        }

        return problems;
    }

    // The problems of the data sources of one method that return TestDataRow<…>: each is called and enumerated as TUnit
    // would, and what it throws is a problem ("<Class>.<Method>: its data source <Source> throws: …", one line per problem
    // of a ScenarioModelException). A static data source only; one that returns plain values is not called, because it
    // reads no models. Called for the [Test] methods of the assembly, and by the tests for methods that TUnit does not run.
    internal static IReadOnlyList<string> DataSourceProblems(MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(method);

        var problems = new List<string>();
        foreach (var attribute in method.GetCustomAttributes<MethodDataSourceAttribute>(inherit: true))
        {
            var provider = attribute.ClassProvidingDataSource ?? method.DeclaringType!;
            var source = provider.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .FirstOrDefault(candidate => string.Equals(candidate.Name, attribute.MethodNameProvidingDataSource, StringComparison.Ordinal));
            if (source is null || !HasDataRows(source.ReturnType))
            {
                continue;
            }

            var where = $"{method.DeclaringType!.Name}.{method.Name}: its data source {provider.Name}.{source.Name} throws";
            try
            {
                var arguments = attribute.Arguments is { Length: > 0 } given ? given : null;
                if (source.Invoke(null, arguments) is IEnumerable rows)
                {
                    foreach (var row in rows)
                    {
                        _ = row;
                    }
                }
            }
            catch (Exception exception)
            {
                // Invoke wraps what the data source throws; an iterator throws while it is enumerated, unwrapped.
                var thrown = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
                problems.AddRange(thrown is ScenarioModelException models
                    ? models.Problems.Select(problem => $"{where}: {problem}")
                    : [$"{where} {thrown.GetType().Name}: {thrown.Message.ReplaceLineEndings(" ")}"]);
            }
        }

        return problems;
    }

    private static bool IsTest(MethodInfo method)
    {
        return method.IsDefined(typeof(BaseTestAttribute), inherit: true);
    }

    // TestDataRow<…>, or a type built of it: IEnumerable<TestDataRow<T>>, an array of them, Func<TestDataRow<T>>, ….
    private static bool HasDataRows(Type type)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(TestDataRow<>))
        {
            return true;
        }

        return type.HasElementType
            ? HasDataRows(type.GetElementType()!)
            : type.IsGenericType && type.GetGenericArguments().Any(HasDataRows);
    }
}
