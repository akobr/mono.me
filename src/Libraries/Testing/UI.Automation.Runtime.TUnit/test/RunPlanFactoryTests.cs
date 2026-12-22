using System.Security.Cryptography;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit.UnitTests.Fixtures;
using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

public sealed class RunPlanFactoryTests
{
    private const string NoTarget = "Target:BaseUrl is not set: the tests are skipped.";

    [Fact]
    public void ConstraintsOf_IsNull_WithoutAny()
    {
        RunPlanFactory.ConstraintsOf([], null, []).ShouldBeNull();
    }

    [Fact]
    public void ConstraintsOf_KeepsTheOrderOfAKey_AndNotTUnitsDefault()
    {
        var constraints = RunPlanFactory.ConstraintsOf(
            [new NotInParallelConstraint(["project-settings"]) { Order = 2 }, new NotInParallelConstraint(["pool"])],
            null,
            []).ShouldNotBeNull();

        var exclusions = constraints.NotInParallel.ShouldNotBeNull();
        exclusions.Select(exclusion => (string.Join(" + ", exclusion.Keys), exclusion.Order)).ShouldBe([("project-settings", (int?)2), ("pool", null)]);
        constraints.ParallelGroups.ShouldBeNull();
        constraints.Limiter.ShouldBeNull();
        constraints.DependsOn.ShouldBeNull();
    }

    [Fact]
    public void ConstraintsOf_HasNoKeys_ForATestThatRunsAlone()
    {
        var constraints = RunPlanFactory.ConstraintsOf([new NotInParallelConstraint([])], null, []).ShouldNotBeNull();

        var alone = constraints.NotInParallel.ShouldHaveSingleItem();
        alone.Keys.ShouldBeEmpty();
        alone.Order.ShouldBeNull();
    }

    [Fact]
    public void ConstraintsOf_HasTheGroup_WithItsOrder()
    {
        var constraints = RunPlanFactory.ConstraintsOf([new ParallelGroupConstraint("browser", 3)], null, []).ShouldNotBeNull();

        constraints.ParallelGroups.ShouldBe([new PlanGroup("browser", 3)]);
        constraints.NotInParallel.ShouldBeNull();
    }

    [Fact]
    public void ConstraintsOf_HasBothConstraintsOfSerial()
    {
        // What [Serial(Order = 4)] adds at discovery.
        var constraints = RunPlanFactory.ConstraintsOf(
            [new ParallelGroupConstraint(SerialAttribute.Key, 0), new NotInParallelConstraint([SerialAttribute.Key]) { Order = 4 }],
            null,
            []).ShouldNotBeNull();

        constraints.ParallelGroups.ShouldBe([new PlanGroup(SerialAttribute.Key, 0)]);
        var exclusion = constraints.NotInParallel.ShouldHaveSingleItem();
        exclusion.Keys.ShouldBe([SerialAttribute.Key]);
        exclusion.Order.ShouldBe(4);
    }

    [Fact]
    public void ConstraintsOf_NamesTheLimiter_ByTheFullNameOfItsType()
    {
        var constraints = RunPlanFactory.ConstraintsOf([], new ThreeAtOnce(), []).ShouldNotBeNull();

        constraints.Limiter.ShouldBe(new PlanLimiter(typeof(ThreeAtOnce).FullName!, 3));
        constraints.NotInParallel.ShouldBeNull();
        constraints.ParallelGroups.ShouldBeNull();
    }

    [Fact]
    public void ConstraintsOf_HasTheDependencies_AsTheyCome()
    {
        var constraints = RunPlanFactory.ConstraintsOf([], null, ["42.Sample/_42.Sample.Tests/Second", "42.Sample/_42.Sample.Tests/First"]).ShouldNotBeNull();

        // RunPlan.Create sorts them.
        constraints.DependsOn.ShouldBe(["42.Sample/_42.Sample.Tests/Second", "42.Sample/_42.Sample.Tests/First"]);
        constraints.NotInParallel.ShouldBeNull();
        constraints.Limiter.ShouldBeNull();
    }

    [Fact]
    public void LeftOutDataSources_AreTheBrokenSourcesTheFilterLeftOut()
    {
        string[] discovered =
        [
            "_42.Sample.Tests.SchemaRestoreTests.1.1.Schema_Restore_DataGenerationError",
            "_42.Sample.Tests.KeyValueTests.1.1.Set_DataGenerationError",
            "_42.Sample.Tests.KeyValueTests.1.1.Set_DataGenerationError",
            "_42.Sample.Tests.SignInTests.1.1.SignIn.1.1.0",
            "_42.Sample.Tests.HistoryTests.1.1.History_DataGenerationError",
        ];
        string[] selected =
        [
            "_42.Sample.Tests.SignInTests.1.1.SignIn.1.1.0",
            "_42.Sample.Tests.HistoryTests.1.1.History_DataGenerationError",
        ];

        RunPlanFactory.LeftOutDataSources(discovered, selected).ShouldBe(
        [
            "_42.Sample.Tests.KeyValueTests.1.1.Set_DataGenerationError",
            "_42.Sample.Tests.SchemaRestoreTests.1.1.Schema_Restore_DataGenerationError",
        ]);
    }

    [Fact]
    public void LeftOutDataSources_IsEmpty_WhenEverySourceWorked()
    {
        RunPlanFactory.LeftOutDataSources(["_42.Sample.Tests.SignInTests.1.1.SignIn.1.1.0"], []).ShouldBeEmpty();
    }

    // The reason of a run without a target says nothing about the test, so the plans of such runs show no skip.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(NoTarget)]
    public void SkipOf_IsNull_WithoutAReason_AndForTheReasonOfARunWithoutATarget(string? reason)
    {
        RunPlanFactory.SkipOf(reason, NoTarget, text => text ?? string.Empty).ShouldBeNull();
    }

    // CI uploads the artifacts of a public repository.
    [Fact]
    public void SkipOf_KeepsAnyOtherReason_WithoutTheSecretsAndEmailsOfTheSettings()
    {
        var settings = new UiAutomationSettings
        {
            Users = new UsersSettings { Pool = [new PoolUserSettings { Email = "ada@example.test", Password = "pw-123" }] },
            BrowserStack = new BrowserStackSettings { AccessKey = "bs-key-456" },
        };
        var redact = RunPlanFactory.SkipRedactor(settings);

        RunPlanFactory.SkipOf("Needs the engine Playwright.", NoTarget, redact).ShouldBe("Needs the engine Playwright.");
        RunPlanFactory.SkipOf("ada@example.test cannot sign in with pw-123 on bs-key-456.", NoTarget, redact).ShouldBe("*** cannot sign in with *** on ***.");
        RunPlanFactory.SkipOf("Waits for the fix.", null, redact).ShouldBe("Waits for the fix.");
    }

    [Fact]
    public void DependsOnIds_AreThePlanIds_AndTUnitsIdsForTestsOutsideTheRun()
    {
        var planIds = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["_42.Sample.Tests.SignInTests.1.1.SignIn.1.1.0"] = "42.Sample/_42.Sample.Tests.SignInTests/SignIn",
            ["_42.Sample.Tests.HistoryTests.1.1.History.1.1.0"] = "42.Sample/_42.Sample.Tests.HistoryTests/History",
        };

        RunPlanFactory.DependsOnIds(["_42.Sample.Tests.HistoryTests.1.1.History.1.1.0", "_42.Sample.Tests.KeyValueTests.1.1.Set.1.1.0"], planIds).ShouldBe(
        [
            "42.Sample/_42.Sample.Tests.HistoryTests/History",
            "_42.Sample.Tests.KeyValueTests.1.1.Set.1.1.0",
        ]);
        RunPlanFactory.DependsOnIds([], planIds).ShouldBeEmpty();
    }

    // Read from the attributes, so also at a test that an attribute skips; null for a class without a fixture.
    [Fact]
    public void FixturesOf_IsTheKeysOfTheSharedFixturesOfTheClass_OrNull()
    {
        RunPlanFactory.FixturesOf(typeof(SharedFixtureRulesTests.InheritedTests)).ShouldBe(["Upper", "annotation-queries", "b-views"]);
        RunPlanFactory.FixturesOf(typeof(SharedFixtureRulesTests.UnkeyedTests)).ShouldBeNull();
        RunPlanFactory.FixturesOf(typeof(VariantTests)).ShouldBeNull();
    }

    [Fact]
    public void ModelOf_IsTheModelHashOfTheVariant_TheHashOfItsCanonicalJson()
    {
        var variant = TestIdentityFactory.FindVariant(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(annotation)").ShouldNotBeNull();
        var model = RunPlanFactory.ModelOf(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(annotation)");

        // The descriptors ($name, $labels) are not part of the model.
        model.ShouldBe(variant.ModelHash);
        model.ShouldBe($"sha256:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{\"kind\":\"annotation\"}")))}");
        RunPlanFactory.ModelOf(typeof(VariantTests), nameof(VariantTests.Restore), "Restore(type)").ShouldNotBe(model);
    }

    [Fact]
    public void ModelOf_IsNull_WithoutJsonModels()
    {
        RunPlanFactory.ModelOf(typeof(TestIdentityFactoryTests.LinkedTests), nameof(TestIdentityFactoryTests.LinkedTests.Linked), "Linked").ShouldBeNull();
        RunPlanFactory.ModelOf(typeof(VariantTests), nameof(VariantTests.Restore), "Restore").ShouldBeNull();
        RunPlanFactory.ModelOf(typeof(VariantTests), nameof(VariantTests.Restore), null).ShouldBeNull();

        // A file that does not parse: the method's failed test says why.
        RunPlanFactory.ModelOf(typeof(BrokenTests), nameof(BrokenTests.Restore), "Restore(type)").ShouldBeNull();
    }

    private sealed class ThreeAtOnce : IParallelLimit
    {
        public int Limit => 3;
    }
}
