using _42.Testing.UI.Automation.Runtime.Planning;
using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit.UnitTests;

public sealed class RunPlanFactoryTests
{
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

    private sealed class ThreeAtOnce : IParallelLimit
    {
        public int Limit => 3;
    }
}
