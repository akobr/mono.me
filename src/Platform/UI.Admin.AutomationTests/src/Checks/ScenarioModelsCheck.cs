using System.Collections;
using System.Reflection;
using System.Text.Json;
using _42.Testing.UI.Automation;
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
//     method's key is missing, and no other check finds it, so the check calls these data sources;
//   - a [Test] method with a key whose rows are not the variants of that key, by name and by value: a data source written
//     in code, or one that leaves out or changes rows, next to a key that nothing reads any more; and a data source beside
//     JsonModels.Read, such as [Arguments], whose rows are in no model;
//   - a [Test] method whose data source returns the variants of another method, of its class or of another one: a copied
//     data source whose typeof(<Class>) or nameof(<Method>) nobody changed gives the test the other test's data and name.
// A [Test] method belongs to the class that declares it: a test inherited from a base class is checked with the models of
// the base class, not with those of the classes that run it. The suite has none.
// And the rule that every test of a case has its data in a model or says why it has none (UnmodelledTests).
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

    private static readonly JsonSerializerOptions CompareOptions = new(JsonSerializerDefaults.Web);

    // Every model file embedded in the assembly, and every [Test] method of the assembly whose data source returns
    // TestDataRow<…>; in the order of the types' full names.
    public static IReadOnlyList<string> Problems(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var types = assembly.GetTypes().OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();
        var variants = VariantNames(types, ScenarioModels.Find);
        return
        [
            .. UnreadResources(assembly.GetName().Name ?? assembly.FullName ?? "?", assembly.GetManifestResourceNames(), types),
            .. types.SelectMany(type => ProblemsOf(type, ScenarioModels.Find, variants)),
        ];
    }

    // Every [Test] method of the assembly that links a case ([TestCase] on it or its class) has exactly one of the two: an
    // entry in its class's model file, or [NoInputModel("<reason>")]. In the order of the types' full names; what is wrong
    // in a file that does not parse is a problem of Problems, and one line here says that its tests are not checked.
    public static IReadOnlyList<string> UnmodelledTests(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return [.. assembly.GetTypes().OrderBy(type => type.FullName, StringComparer.Ordinal).SelectMany(type => UnmodelledTests(type, ScenarioModels.Find))];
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
            var sources = DataSourcesOf(method);
            if (!sources.Any(source => source is MethodDataSourceAttribute))
            {
                problems.Add($"{models.Source}: {key} has no [MethodDataSource]; a test with JSON models takes its variants from JsonModels.Read.");
            }
            else if (sources.Count > 1)
            {
                problems.Add($"{models.Source}: {key} has {sources.Count} data sources ({Names(sources)}); a test with JSON models takes its variants from JsonModels.Read only.");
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

    // The names of the variants of every model file of the types ("<Method>(<$name>)"); a file that does not parse is a
    // problem of ProblemsOf and has none here.
    internal static IReadOnlySet<string> VariantNames(IEnumerable<Type> types, Func<Type, ScenarioModelFile?> find)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(find);

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            try
            {
                if (find(type) is { } models)
                {
                    names.UnionWith(models.Methods.SelectMany(models.VariantsOf).Select(variant => variant.DisplayName));
                }
            }
            catch (ScenarioModelException)
            {
                // Reported with its problems by ProblemsOf.
            }
        }

        return names;
    }

    // The problems of one type: its model file from find (ScenarioModels.Find), and the data sources of its [Test]
    // methods, with the names of all variants of the assembly (VariantNames). A problem the file's own check found is not
    // repeated as a failure of a data source that reads the file.
    internal static IReadOnlyList<string> ProblemsOf(Type type, Func<Type, ScenarioModelFile?> find, IReadOnlySet<string> variants)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(variants);

        var problems = new List<string>();
        ScenarioModelFile? models = null;
        try
        {
            models = find(type);
            if (models is not null)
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
            problems.AddRange(DataSourceProblems(method, models, variants).Where(problem => !reported.Any(known => problem.EndsWith(known, StringComparison.Ordinal))));
        }

        return problems;
    }

    // The problems of one type's [Test] methods (ModelProblem), with its model file from find (ScenarioModels.Find).
    internal static IReadOnlyList<string> UnmodelledTests(Type type, Func<Type, ScenarioModelFile?> find)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(find);

        var tests = type.GetMethods(Declared).Where(IsTest).OrderBy(method => method.Name, StringComparer.Ordinal).ToList();
        if (tests.Count == 0)
        {
            return [];
        }

        try
        {
            var models = find(type);
            return [.. tests.Select(method => ModelProblem(method, models)).OfType<string>()];
        }
        catch (ScenarioModelException)
        {
            return [$"{type.Name}: {type.Name}.json does not parse, so its {tests.Count} tests are not checked."];
        }
    }

    // What is wrong between a test, its model and [NoInputModel], or null: a test of a case with neither or with both, a
    // variant of a case that holds no data, and a [NoInputModel] without a reason, on a test that links no case, or on one
    // that takes data (a parameter other than the token, or a data source). A data source written in code is no model: its
    // data is not in the file next to the class. Next to a key of the file it is a problem of DataSourceProblems. Called
    // for the [Test] methods of a type, and by the tests for methods that TUnit does not run.
    internal static string? ModelProblem(MethodInfo method, ScenarioModelFile? models)
    {
        ArgumentNullException.ThrowIfNull(method);

        var type = method.DeclaringType!;
        var hasModel = models is not null && models.Methods.Contains(method.Name, StringComparer.Ordinal);
        var hasCase = method.IsDefined(typeof(TestCaseAttribute), inherit: true) || type.IsDefined(typeof(TestCaseAttribute), inherit: true);
        var withoutData = hasModel
            ? string.Join(", ", models!.VariantsOf(method.Name).Where(variant => (hasCase || variant.Case is not null) && !variant.Model.EnumerateObject().Any()).Select(variant => variant.Name))
            : string.Empty;
        var takes = DataOf(method);
        var problem = (hasModel, hasCase, method.GetCustomAttribute<NoInputModelAttribute>()) switch
        {
            (false, true, null) => $"links a case, but has no input model and does not say why; give it an entry in {type.Name}.json (JsonModels.Read), or [NoInputModel(\"<reason>\")] when it creates, enters and generates nothing, and picks nothing as its parameter.",
            (true, _, not null) => $"has an input model in {type.Name}.json and [NoInputModel]; remove the one that is not true.",
            (true, _, null) when withoutData.Length > 0 => $"has an input model without data in {type.Name}.json ({withoutData}); give the variant what the test creates, enters, generates and picks, or remove the entry and say with [NoInputModel(\"<reason>\")] what the test does.",
            (false, false, not null) => "has [NoInputModel], but links no case; only a test of a case needs a model or a reason.",
            (false, true, not null) when takes.Length > 0 => $"has [NoInputModel], but takes data ({takes}); give it an entry in {type.Name}.json (JsonModels.Read) instead.",
            (_, _, { Reason: var reason }) when string.IsNullOrWhiteSpace(reason) => "has [NoInputModel] without a reason; say in one sentence what the test does.",
            _ => null,
        };

        return problem is null ? null : $"{type.Name}.{method.Name} {problem}";
    }

    // The problems of the data sources of one method, with the model file of its class and the names of all variants of the
    // assembly (VariantNames). Each that returns TestDataRow<…> is called and enumerated as TUnit would, and what it throws
    // is a problem ("<Class>.<Method>: its data source <Source> throws: …", one line per problem of a
    // ScenarioModelException). The rows of a method with a key in the file are the variants of the key, all of them and in
    // their order, with the names ("<Method>(<$name>)") and the values that JsonModels.Read gives them. The rows of any
    // other method are its own business, unless they have the names of variants of another method. Static data sources
    // only; one that returns plain values is not called, because it reads no models. Called for the [Test] methods of the
    // assembly, and by the tests for methods that TUnit does not run.
    internal static IReadOnlyList<string> DataSourceProblems(MethodInfo method, ScenarioModelFile? models, IReadOnlySet<string> variants)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(variants);

        var own = models is not null && models.Methods.Contains(method.Name, StringComparer.Ordinal)
            ? models.VariantsOf(method.Name)
            : null;

        var problems = new List<string>();
        foreach (var attribute in method.GetCustomAttributes<MethodDataSourceAttribute>(inherit: true))
        {
            var provider = attribute.ClassProvidingDataSource ?? method.DeclaringType!;
            var where = $"{method.DeclaringType!.Name}.{method.Name}: its data source {provider.Name}.{attribute.MethodNameProvidingDataSource}";
            var source = provider.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .FirstOrDefault(candidate => string.Equals(candidate.Name, attribute.MethodNameProvidingDataSource, StringComparison.Ordinal));
            if (own is not null && (source is null || !ReturnsRows(source.ReturnType)))
            {
                problems.Add($"{where} is no static method that returns TestDataRow<…> or a collection of it, but {models!.Source} has the key {method.Name}; a test with JSON models takes its variants from JsonModels.Read.");
                continue;
            }

            if (source is null || !HasDataRows(source.ReturnType))
            {
                continue;
            }

            List<object?> rows;
            try
            {
                var arguments = attribute.Arguments is { Length: > 0 } given ? given : null;
                rows = source.Invoke(null, arguments) switch
                {
                    null => [],
                    IEnumerable several => [.. several.Cast<object?>()],
                    var one => [one],
                };
            }
            catch (Exception exception)
            {
                // Invoke wraps what the data source throws; an iterator throws while it is enumerated, unwrapped.
                var thrown = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
                problems.AddRange(thrown is ScenarioModelException broken
                    ? broken.Problems.Select(problem => $"{where} throws: {problem}")
                    : [$"{where} throws {thrown.GetType().Name}: {thrown.Message.ReplaceLineEndings(" ")}"]);
                continue;
            }

            var names = rows.Select(DisplayNameOf).ToList();
            var ownNames = (own ?? []).Select(variant => variant.DisplayName).ToList();
            var others = names.OfType<string>().Where(name => variants.Contains(name) && !ownNames.Contains(name, StringComparer.Ordinal)).ToList();
            if (others.Count > 0)
            {
                problems.Add($"{where} returns the variants of another test: {string.Join(", ", others)}; JsonModels.Read takes typeof({method.DeclaringType!.Name}) and nameof({method.Name}).");
            }
            else if (own is not null && !names.SequenceEqual(ownNames, StringComparer.Ordinal))
            {
                problems.Add($"{where} does not return the variants of {models!.Source}: it returns {Listed(names)}, and the file has {Listed(ownNames)}; return the rows of JsonModels.Read as they are, or remove the key {method.Name}.");
            }
            else if (own is not null && own.Where((variant, index) => !HasTheModelOf(rows[index], variant)).Select(variant => variant.DisplayName).ToList() is { Count: > 0 } changed)
            {
                problems.Add($"{where} returns other values than {models!.Source} for {string.Join(", ", changed)}; return the rows of JsonModels.Read as they are, or remove the key {method.Name}.");
            }
        }

        return problems;
    }

    // What a test takes from outside its body, as its author reads it: "FixtureModel model, [MethodDataSource]"; empty for
    // a test without parameters, or with only the token that TUnit gives.
    private static string DataOf(MethodInfo method)
    {
        var parameters = method.GetParameters()
            .Where(parameter => parameter.ParameterType != typeof(CancellationToken))
            .Select(parameter => $"{parameter.ParameterType.Name} {parameter.Name}");
        return string.Join(", ", parameters.Concat(DataSourcesOf(method).Select(NameOf)));
    }

    // The attributes that give the method its arguments: [MethodDataSource], [Arguments], [MatrixDataSource], ….
    private static List<IDataSourceAttribute> DataSourcesOf(MethodInfo method)
    {
        return [.. method.GetCustomAttributes(inherit: true).OfType<IDataSourceAttribute>()];
    }

    private static string Names(IEnumerable<IDataSourceAttribute> sources)
    {
        return string.Join(", ", sources.Select(NameOf));
    }

    // "[MethodDataSource]" of MethodDataSourceAttribute, also of a generic one.
    private static string NameOf(IDataSourceAttribute source)
    {
        var name = source.GetType().Name.Split('`')[0];
        return $"[{(name.EndsWith(nameof(Attribute), StringComparison.Ordinal) ? name[..^nameof(Attribute).Length] : name)}]";
    }

    private static string Listed(IReadOnlyCollection<string?> names)
    {
        return names.Count == 0 ? "no row" : string.Join(", ", names.Select(name => name ?? "a row without a name"));
    }

    private static bool IsTest(MethodInfo method)
    {
        return method.IsDefined(typeof(BaseTestAttribute), inherit: true);
    }

    // The name a TestDataRow<…> gives its test; null for a row without a name.
    private static string? DisplayNameOf(object? row)
    {
        return row?.GetType().GetProperty(nameof(TestDataRow<object>.DisplayName))?.GetValue(row) as string;
    }

    // Whether the row's data is the variant's model, bound to the type of the data as JsonModels.Read binds it. Compared as
    // JSON, because two records with equal arrays are not equal.
    private static bool HasTheModelOf(object? row, ScenarioVariant variant)
    {
        if (row?.GetType().GetProperty(nameof(TestDataRow<object>.Data)) is not { } property || property.GetValue(row) is not { } data)
        {
            return false;
        }

        try
        {
            return string.Equals(
                JsonSerializer.Serialize(data, property.PropertyType, CompareOptions),
                JsonSerializer.Serialize(variant.Bind(property.PropertyType), property.PropertyType, CompareOptions),
                StringComparison.Ordinal);
        }
        catch (ScenarioModelException)
        {
            // The variant does not bind to the type, so JsonModels.Read cannot have made the row.
            return false;
        }
    }

    private static bool IsDataRow(Type type)
    {
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(TestDataRow<>);
    }

    // TestDataRow<…> or a collection of it, the shapes that JsonModels.Read gives.
    private static bool ReturnsRows(Type type)
    {
        return IsDataRow(type) || type.GetInterfaces().Append(type)
            .Any(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>) && IsDataRow(candidate.GetGenericArguments()[0]));
    }

    // TestDataRow<…>, a collection of it, also one with a type of its own (class Rows : List<TestDataRow<T>>), or a type built
    // of it: an array of them, Func<TestDataRow<T>>, ….
    private static bool HasDataRows(Type type)
    {
        if (ReturnsRows(type))
        {
            return true;
        }

        return type.HasElementType
            ? HasDataRows(type.GetElementType()!)
            : type.IsGenericType && type.GetGenericArguments().Any(HasDataRows);
    }
}
