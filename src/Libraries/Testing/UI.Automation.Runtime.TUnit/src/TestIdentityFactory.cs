using System.Collections.Concurrent;
using System.Reflection;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// A TUnit test as a TestIdentity. The id is stable across runs and machines: <Assembly>/<Class>/<Method>, plus the
// display name for a data-driven case ("Data(1, one)"); TUnit's context ids are GUIDs per run. A test that runs as
// several instances (method or class arguments, [Repeat]) also gets #<hash> of TUnit's TestDetails.TestId, which holds
// the class row, the method row and the repeat index: the display name tells neither class rows nor repetitions
// apart, nor rows whose arguments format the same. The id keys the report claims, the seeds of the generated data and
// the artifact folders, so it must be unique per instance. Categories are TUnit's ([Category] and the attributes
// derived from it). The [TestCase] links of the method and its class are read by reflection: TUnit's source generator
// keeps only attributes related to TUnit types, and the engine-neutral [TestCase] is not one of them.
//
// A variant of the JSON models of the class (JsonModels) is found by its class, its method and its display name,
// "<Method>(<$name>)", whatever the order of the rows or the argument instance. Its $name is unique in the method, so
// its id has no hash of the method's rows (class rows and [Repeat] still add one), and its $case, when it has one, is
// its only case link, in place of the method's and the class's [TestCase]. Its $labels are among the categories, and its
// $name is the identity's Variant.
public static class TestIdentityFactory
{
    private static readonly ConcurrentDictionary<(Type Type, string Method), TestCaseLink[]> Cases = new();

    public static TestIdentity Create(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var details = context.Metadata.TestDetails;
        var displayName = context.Metadata.DisplayName;
        var variant = FindVariant(details.ClassType, details.MethodName, displayName);

        return Create(
            details.ClassType,
            details.MethodName,
            displayName,
            IsOneOfSeveral(details, variant) ? details.TestId : null,
            details.Categories,
            variant);
    }

    // instanceId: TUnit's TestId of a test that runs as several instances; null for a test that runs once.
    public static string CreateId(string assembly, string className, string methodName, string? displayName, string? instanceId = null)
    {
        var id = $"{assembly}/{className}/{methodName}";
        if (!string.IsNullOrEmpty(displayName) && !string.Equals(displayName, methodName, StringComparison.Ordinal))
        {
            id = $"{id}/{displayName}";
        }

        return string.IsNullOrEmpty(instanceId) ? id : $"{id}#{StableHash.Fnv1a32(instanceId):x8}";
    }

    // Whether TUnit builds more than one test of the method: data rows of the method or the class, or [Repeat].
    public static bool IsOneOfSeveral(TestDetails details)
    {
        return IsOneOfSeveral(details, variant: null);
    }

    // As above; for a variant of the JSON models, the method's rows leave the hash out (its $name is unique in the method).
    public static bool IsOneOfSeveral(TestDetails details, ScenarioVariant? variant)
    {
        ArgumentNullException.ThrowIfNull(details);

        return IsOneOfSeveral(
            details.TestMethodArguments?.Length ?? 0,
            details.TestClassArguments?.Length ?? 0,
            details.GetAttributes<RepeatAttribute>().Select(repeat => repeat.Times).DefaultIfEmpty().Max(),
            variant);
    }

    // The variant of the class's JSON models whose display name, "<Method>(<$name>)", is the test's; null for a test
    // without models, and for a file that does not parse (the method's failed test, from JsonModels.Read, says why).
    public static ScenarioVariant? FindVariant(Type classType, string methodName, string? displayName)
    {
        ArgumentNullException.ThrowIfNull(classType);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);

        if (string.IsNullOrEmpty(displayName))
        {
            return null;
        }

        try
        {
            return FindVariant(ScenarioModels.Find(classType), methodName, displayName);
        }
        catch (ScenarioModelException)
        {
            return null;
        }
    }

    // The variant's $case alone when it has one, else the [TestCase] links of the method and the class (FindCases).
    public static IReadOnlyList<TestCaseLink> CasesOf(Type classType, string methodName, ScenarioVariant? variant)
    {
        ArgumentNullException.ThrowIfNull(classType);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);

        return variant?.Case is { } link ? [link] : FindCases(classType, methodName);
    }

    // The [TestCase] links of every method of the name (overloads share them) and of the class and its base classes.
    public static IReadOnlyList<TestCaseLink> FindCases(Type classType, string methodName)
    {
        ArgumentNullException.ThrowIfNull(classType);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);

        return Cases.GetOrAdd((classType, methodName), static key =>
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            return key.Type.GetMethods(flags)
                .Where(method => string.Equals(method.Name, key.Method, StringComparison.Ordinal))
                .SelectMany(method => method.GetCustomAttributes<TestCaseAttribute>(inherit: true))
                .Concat(key.Type.GetCustomAttributes<TestCaseAttribute>(inherit: true))
                .Select(attribute => attribute.ToLink())
                .Distinct()
                .ToArray();
        });
    }

    // The identity of a test of the class and method, with TUnit's categories and the variant it runs, if any.
    internal static TestIdentity Create(Type classType, string methodName, string? displayName, string? instanceId, IEnumerable<string> categories, ScenarioVariant? variant)
    {
        var assembly = classType.Assembly.GetName().Name ?? string.Empty;
        var className = classType.FullName ?? classType.Name;

        return new TestIdentity(
            CreateId(assembly, className, methodName, displayName, instanceId),
            string.IsNullOrEmpty(displayName) ? methodName : displayName,
            className,
            methodName,
            assembly,
            categories.Concat(variant?.Labels ?? []).Distinct(StringComparer.Ordinal).ToArray(),
            CasesOf(classType, methodName, variant))
        {
            Variant = variant?.Name,
        };
    }

    internal static ScenarioVariant? FindVariant(ScenarioModelFile? file, string methodName, string displayName)
    {
        return file?.VariantsOf(methodName).FirstOrDefault(variant => string.Equals(variant.DisplayName, displayName, StringComparison.Ordinal));
    }

    internal static bool IsOneOfSeveral(int methodArguments, int classArguments, int repeats, ScenarioVariant? variant = null)
    {
        return (methodArguments > 0 && variant is null) || classArguments > 0 || repeats > 0;
    }
}
