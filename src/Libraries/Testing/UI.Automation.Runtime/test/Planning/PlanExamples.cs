using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Planning;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Planning;

// The plans of the planning tests: the example of the reference (Fixtures/plan.json) built in code, short tests, and the
// text of a plan as the writer writes it.
internal static class PlanExamples
{
    public const string SchemaRestore = "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreTests/Schema_Restore/Schema_Restore(type)";

    public const string Register = "42.Platform.Cli.AutomationTests/_42.Platform.Cli.AutomationTests.Tests.SignIn.LogoutTests/Register_NewUser_CreatesAccountAndProject";

    // Two tests of a run of the CLI suite with the recording profile, in no particular order.
    public static RunPlan Example()
    {
        return RunPlan.Create(
            "42.Platform.Cli.AutomationTests",
            "/**[(Category=Area-Schemas)|(Category=Area-SignIn)]",
            new PlanSeed(1234, Fixed: true),
            [
                new PlannedTest(
                    Register,
                    ["Terminal", "Requires-Registration", "Area-SignIn", "FreshSignIn"],
                    new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = ["250"] },
                    Reported: true,
                    Constraints: new PlanConstraints(NotInParallel: [new PlanExclusion(["registration-user"], 2)])),
                new PlannedTest(
                    SchemaRestore,
                    ["DisposableProject", "Area-Schemas"],
                    new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = ["491"], ["Repository"] = ["SCH-TYP-06"] },
                    Reported: true,
                    Variant: "type"),
            ]);
    }

    // A test with one category and no case.
    public static PlannedTest Test(string id)
    {
        return new PlannedTest(id, ["Elementary"], new Dictionary<string, IReadOnlyList<string>>(), Reported: true);
    }

    public static RunPlan Plan(params PlannedTest[] tests)
    {
        return RunPlan.Create("Suite", null, null, tests);
    }

    // The embedded Planning/Fixtures/<name>, with LF line ends whatever the checkout did.
    public static string Fixture(string name)
    {
        var resource = $"{typeof(PlanExamples).Namespace}.Fixtures.{name}";
        using var stream = typeof(PlanExamples).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The fixture {resource} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    // The plan as plan.json holds it.
    public static string Text(RunPlan plan)
    {
        return JsonSerializer.Serialize(plan, PlanJsonContext.Instance.RunPlan) + "\n";
    }
}
