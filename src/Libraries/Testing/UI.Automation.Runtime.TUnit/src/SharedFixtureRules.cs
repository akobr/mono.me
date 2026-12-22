using System.Reflection;
using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// How test classes take their shared fixtures (SharedFixture), read from the attributes by reflection
// (CustomAttributeData), so no fixture is created. A suite runs Check as a test without a target; the plan of a run
// lists KeysOf at each test.
public static class SharedFixtureRules
{
    private const BindingFlags DeclaredProperties = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // What is wrong with how the test classes of an assembly take their fixtures; empty when nothing is. It reads the
    // concrete classes that derive from AutomationTest, with the properties of their base classes: a public constructor
    // with parameters, and a property of a SharedFixture type without [ClassDataSource<T>] with SharedType.Keyed and a key.
    public static IReadOnlyList<string> Check(Assembly tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return Check(TypesOf(tests));
    }

    // The keys of the shared fixtures a test class reads, sorted ordinally; for the plan of a run.
    public static IReadOnlyList<string> KeysOf(Type testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);

        return FixturePropertiesOf(testClass)
            .Select(KeyOf)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    // Check of the given types, of which it reads the test classes.
    internal static IReadOnlyList<string> Check(IEnumerable<Type> types)
    {
        ArgumentNullException.ThrowIfNull(types);

        var problems = new List<string>();
        foreach (var type in types.Where(IsTestClass).OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            var name = type.FullName ?? type.Name;
            if (type.GetConstructors().Any(constructor => constructor.GetParameters().Length > 0))
            {
                problems.Add($"{name}: its constructor has parameters. A class argument changes the ids of the class's tests, and a test whose argument cannot be made is missing from results.jsonl. Take a fixture through a property: [ClassDataSource<T>(Shared = SharedType.Keyed, Key = \"…\")] public required T … {{ get; init; }}");
            }

            foreach (var property in FixturePropertiesOf(type).Where(property => KeyOf(property) is null))
            {
                problems.Add($"{name}.{property.Name}: a shared fixture needs [ClassDataSource<T>(Shared = SharedType.Keyed, Key = \"…\")]; without it each test sets the fixture up again, or never.");
            }
        }

        return problems;
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    private static bool IsTestClass(Type type)
    {
        return type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && typeof(AutomationTest).IsAssignableFrom(type);
    }

    // The properties of a SharedFixture type of the class and its base classes, the most derived one of each name, by
    // name.
    private static IEnumerable<PropertyInfo> FixturePropertiesOf(Type type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = new List<PropertyInfo>();
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            properties.AddRange(current.GetProperties(DeclaredProperties).Where(property => typeof(SharedFixture).IsAssignableFrom(property.PropertyType) && seen.Add(property.Name)));
        }

        return properties.OrderBy(property => property.Name, StringComparer.Ordinal);
    }

    // The key of the property's [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]; null without one.
    private static string? KeyOf(PropertyInfo property)
    {
        foreach (var attribute in property.GetCustomAttributesData())
        {
            if (attribute.AttributeType is not { IsGenericType: true } type || type.GetGenericTypeDefinition() != typeof(ClassDataSourceAttribute<>))
            {
                continue;
            }

            var keyed = false;
            string? key = null;
            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.MemberName == nameof(ClassDataSourceAttribute<>.Shared) && argument.TypedValue.Value is { } shared)
                {
                    keyed = Convert.ToInt32(shared, System.Globalization.CultureInfo.InvariantCulture) == (int)SharedType.Keyed;
                }
                else if (argument.MemberName == nameof(ClassDataSourceAttribute<>.Key))
                {
                    key = argument.TypedValue.Value as string;
                }
            }

            if (keyed && !string.IsNullOrWhiteSpace(key))
            {
                return key;
            }
        }

        return null;
    }
}
