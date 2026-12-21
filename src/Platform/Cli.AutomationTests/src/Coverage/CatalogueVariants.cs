using System.Reflection;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using TUnit.Core;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// The rules of a variant row of the catalogue (the Test cell "<Method>(<variant>)") besides those of every row
// (CatalogueTests.EveryAutomatedCase_MatchesItsRow): its test is a variant of the JSON models of the test's class
// (<Class>.json next to <Class>.cs, ScenarioModels), and
//   - the variant's $case is the row's Testiny id (the reference of a row without one, whose case has a case file),
//     and the method has no [TestCase]: one row is one case and the catalogue's ids are unique, so two variants never
//     share a case;
//   - the method takes its variants through [MethodDataSource] (JsonModels.Read) and its model as its only parameter,
//     and every variant binds to that parameter's type (ScenarioVariant.Bind), so that a model error fails the coverage
//     checks of a pull request, which need no target, and not only a run against a target;
//   - no label of the variant is a category of the suite (CliCategories, Requires-<feature>, Machine-<name>): CliTest
//     switches modes on them, and the row's modes would no longer show in the method's attributes;
//   - the Covers of the variant rows of one method are compared once, as one row (OneRow), with the method's [Covers]:
//     a row names a command by its last word only (restore), so it does not tell which [Covers] is its variant's.
//     Variant on a [Covers] does, for the coverage of a command whose one variant has $skip (AreAllSkipped).
public static class CatalogueVariants
{
    // The categories CliTest acts on, from the constants of CliCategories, and RequiresMachineAttribute's prefix; a value
    // that ends with '-' is a prefix ("Requires-", "Machine-").
    private static readonly IReadOnlyList<string> SuiteCategories =
    [
        .. typeof(CliCategories).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!),
        RequiresMachineAttribute.MachinePrefix,
    ];

    // The differences between a variant row and its test: the variant of the method, with the [TestCase] ids of the
    // method and its class.
    public static IReadOnlyList<string> Compare(CatalogueCase row, ScenarioVariant variant, MethodInfo method, IReadOnlyList<string> testCaseIds)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(testCaseIds);

        var differences = new List<string>();
        if (testCaseIds.Count > 0)
        {
            differences.Add($"[TestCase] links {string.Join(", ", testCaseIds)}; a method with variants has no [TestCase], each variant links its own case with \"$case\".");
        }

        if (variant.Case is not { } link)
        {
            differences.Add($"$case is missing; the variant \"{variant.Name}\" of {method.Name} in {variant.Source} needs \"$case\": {row.CaseIdLiteral}.");
        }
        else if (!string.Equals(link.Id, row.CaseId, StringComparison.Ordinal))
        {
            differences.Add($"$case is {link.Id}, the row's {row.CaseIdName} is {row.CaseId}.");
        }

        foreach (var label in variant.Labels.Where(IsSuiteCategory))
        {
            differences.Add($"$labels: \"{label}\" is a category of the CLI suite ({string.Join(", ", SuiteCategories.Select(category => category.EndsWith('-') ? category + "…" : category))}), which CliTest acts on; the method's attributes give it to all its variants.");
        }

        if (!method.IsDefined(typeof(MethodDataSourceAttribute), inherit: false))
        {
            differences.Add("[MethodDataSource] is missing; a method with variants takes them from JsonModels.Read.");
        }

        var parameters = method.GetParameters();
        if (parameters.Length != 1)
        {
            differences.Add($"model: {method.Name} takes {parameters.Length} parameters; a method with variants takes its model as its only parameter.");
        }
        else
        {
            try
            {
                _ = variant.Bind(parameters[0].ParameterType);
            }
            catch (ScenarioModelException exception)
            {
                differences.AddRange(exception.Problems.Select(problem => $"model: {problem}"));
            }
        }

        return differences;
    }

    // The variant rows of one method as one row for CatalogueCovers.Compare: the first of them in the catalogue, with the
    // Covers of all of them in the order of the catalogue.
    public static CatalogueCase OneRow(IReadOnlyList<CatalogueCase> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            throw new ArgumentException("One row needs a row.", nameof(rows));
        }

        var ordered = rows.OrderBy(row => row.Line).ToList();
        return ordered[0] with { Covers = [.. ordered.SelectMany(row => row.Covers)] };
    }

    // Whether CliTest acts on the label as a category; compared without case, like the library's reserved labels.
    public static bool IsSuiteCategory(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        return SuiteCategories.Any(category => category.EndsWith('-')
            ? label.StartsWith(category, StringComparison.OrdinalIgnoreCase)
            : string.Equals(label, category, StringComparison.OrdinalIgnoreCase));
    }

    // Whether the method has variants in the file and every one of them has $skip, or the one named does: a [Covers] of
    // them is then gated like one of a [Skip] method (CoversUsage).
    public static bool AreAllSkipped(ScenarioModelFile? file, string method, string? variantName = null)
    {
        ArgumentNullException.ThrowIfNull(method);
        var variants = (file?.VariantsOf(method) ?? []).Where(variant => variantName is null || variant.Name == variantName).ToList();
        return variants.Count > 0 && variants.All(variant => variant.Skip is not null);
    }

    // What is wrong with the Variant of a [Covers] of the method: null without one, and for a variant of the file.
    public static string? VariantProblem(ScenarioModelFile? file, string method, string? variantName)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (variantName is null)
        {
            return null;
        }

        var names = (file?.VariantsOf(method) ?? []).Select(variant => variant.Name).ToList();
        return names.Contains(variantName, StringComparer.Ordinal)
            ? null
            : $"'{variantName}' is no variant of {method} ({(names.Count == 0 ? "it has none" : $"it has {string.Join(", ", names)}")}).";
    }
}
