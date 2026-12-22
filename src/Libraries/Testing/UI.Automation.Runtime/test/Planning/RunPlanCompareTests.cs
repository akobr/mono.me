using _42.Testing.UI.Automation.Runtime.Planning;
using static _42.Testing.UI.Automation.Runtime.UnitTests.Planning.PlanExamples;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Planning;

public sealed class RunPlanCompareTests
{
    [Fact]
    public void Compare_OfTwoEqualPlans_GivesNothing()
    {
        RunPlan.Compare(Example(), Example()).ShouldBeEmpty();
    }

    [Fact]
    public void Compare_NamesATestOnlyInAfter_AndOneOnlyInBefore()
    {
        var changes = RunPlan.Compare(Plan(Test("a"), Test("b")), Plan(Test("b"), Test("c")));

        Lines(changes).ShouldBe(["- a", "+ c"]);
        changes[0].Kind.ShouldBe(PlanChangeKind.Removed);
        changes[0].TestId.ShouldBe("a");
        changes[0].Part.ShouldBeNull();
        changes[1].Kind.ShouldBe(PlanChangeKind.Added);
    }

    // The id is the only link between two plans.
    [Fact]
    public void Compare_OfARenamedTest_IsARemovalAndAnAddition()
    {
        Lines(RunPlan.Compare(Plan(Test("Tests/Old")), Plan(Test("Tests/New")))).ShouldBe(["+ Tests/New", "- Tests/Old"]);
    }

    [Fact]
    public void Compare_NamesEachChangedPartOfTheRun()
    {
        var before = RunPlan.Create("Suite", "/**[Category=Elementary]", new PlanSeed(1234, Fixed: true), []);
        var after = RunPlan.Create("Other", null, null, []);

        var changes = RunPlan.Compare(before, after);

        Lines(changes).ShouldBe([
            "~ run: suite Suite -> Other",
            "~ run: filter /**[Category=Elementary] -> none",
            "~ run: seed 1234 -> none",
        ]);
        changes[0].ShouldBe(new PlanChange(PlanChangeKind.Changed, null, "suite", "Suite", "Other"));
    }

    // A random seed is what a person needs to repeat the run, not a difference.
    [Fact]
    public void Compare_LeavesOutTwoRandomSeeds_ButNotAFixedSeedAgainstARandomOne()
    {
        var random = RunPlan.Create("Suite", null, new PlanSeed(1, Fixed: false), []);
        var otherRandom = RunPlan.Create("Suite", null, new PlanSeed(2, Fixed: false), []);
        var none = RunPlan.Create("Suite", null, null, []);
        var fixedSeed = RunPlan.Create("Suite", null, new PlanSeed(2, Fixed: true), []);

        RunPlan.Compare(random, otherRandom).ShouldBeEmpty();
        RunPlan.Compare(random, none).ShouldBeEmpty();
        Lines(RunPlan.Compare(random, fixedSeed)).ShouldBe(["~ run: seed none -> 2"]);
    }

    // Every part of a test that can change, each alone, with its text.
    [Fact]
    public void Compare_NamesAChangedPartOfATest_WithItsText()
    {
        var test = Test("t");
        (PlannedTest Before, PlannedTest After, string Line)[] parts =
        [
            (test, test with { Variant = "type" }, "~ t: variant none -> type"),
            (test, test with { Skip = "Requires the webkit engine; the run uses chromium." }, "~ t: skip none -> Requires the webkit engine; the run uses chromium."),
            (test, test with { Model = "sha256:ab" }, "~ t: model none -> sha256:ab"),
            (test with { Categories = ["Area-SignIn", "Terminal"] }, test with { Categories = ["Area-SignIn"] }, "~ t: categories Area-SignIn, Terminal -> Area-SignIn"),
            (test with { Categories = [] }, test, "~ t: categories none -> Elementary"),
            (test with { Cases = Cases("Testiny", "491") }, test with { Cases = Cases("Testiny", "492") }, "~ t: cases Testiny 491 -> 492"),
            (test, test with { Cases = Cases("Testiny", "492", "491") }, "~ t: cases Testiny none -> 491, 492"),
            (test, test with { Reported = false }, "~ t: reported true -> false"),
            (test, With(test, new PlanConstraints(NotInParallel: [new PlanExclusion(["registration-user"], 2)])), "~ t: notInParallel none -> registration-user (order 2)"),
            (test, With(test, new PlanConstraints(NotInParallel: [new PlanExclusion(["file", "db"]), new PlanExclusion([])])), "~ t: notInParallel none -> alone; db + file"),
            (test, With(test, new PlanConstraints(ParallelGroups: [new PlanGroup("ui-automation-serial", 0)])), "~ t: parallelGroups none -> ui-automation-serial (order 0)"),
            (test, With(test, new PlanConstraints(Limiter: new PlanLimiter("Sessions", 5))), "~ t: limiter none -> Sessions (limit 5)"),
            (test, With(test, new PlanConstraints(DependsOn: ["s/b", "s/a"])), "~ t: dependsOn none -> s/a, s/b"),
            (test, test with { Fixtures = ["annotation-queries"] }, "~ t: fixtures none -> annotation-queries"),
            (test with { Fixtures = ["views", "annotation-queries"] }, test with { Fixtures = ["annotation-queries"] }, "~ t: fixtures annotation-queries, views -> annotation-queries"),
        ];

        var lines = parts.Select(part => string.Join(" | ", Lines(RunPlan.Compare(Plan(part.Before), Plan(part.After))))).ToArray();

        lines.ShouldBe(parts.Select(part => part.Line).ToArray());
    }

    // One line per part, in the order of the parts; a system is a part of its own.
    [Fact]
    public void Compare_GivesOneLinePerChangedPart_InTheOrderOfTheParts()
    {
        var before = Test("t") with { Cases = Cases("Testiny", "491"), Variant = "type" };
        var after = Test("t") with
        {
            Cases = new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = ["492"], ["Repository"] = ["SCH-TYP-06"] },
            Variant = "annotation",
            Reported = false,
            Constraints = new PlanConstraints(Limiter: new PlanLimiter("Sessions", 5), DependsOn: ["s/a"]),
            Fixtures = ["annotation-queries"],
        };

        Lines(RunPlan.Compare(Plan(before), Plan(after))).ShouldBe([
            "~ t: variant type -> annotation",
            "~ t: cases Repository none -> SCH-TYP-06",
            "~ t: cases Testiny 491 -> 492",
            "~ t: reported true -> false",
            "~ t: limiter none -> Sessions (limit 5)",
            "~ t: dependsOn none -> s/a",
            "~ t: fixtures none -> annotation-queries",
        ]);
    }

    // The run first, then the tests by id, whatever the order of the plans.
    [Fact]
    public void Compare_ListsTheRunFirst_ThenTheTestsById()
    {
        var before = RunPlan.Create("Suite", null, null, [Test("c"), Test("a") with { Variant = "one" }]);
        var after = RunPlan.Create("Suite", "/**", null, [Test("b"), Test("a") with { Variant = "two" }]);

        Lines(RunPlan.Compare(before, after)).ShouldBe(["~ run: filter none -> /**", "~ a: variant one -> two", "+ b", "- c"]);
    }

    [Fact]
    public void Compare_WritesALineBreakInAValue_AsASpace()
    {
        var changes = RunPlan.Compare(Plan(Test("t")), Plan(Test("t") with { Skip = "First line.\r\nSecond line.\nThird." }));

        Lines(changes).ShouldBe(["~ t: skip none -> First line. Second line. Third."]);
    }

    [Fact]
    public void ToString_OfAHandMadeChange_IsOneLine_WithNoneForAnEmptyText()
    {
        new PlanChange(PlanChangeKind.Changed, "t", "skip", null, "a\nb").ToString().ShouldBe("~ t: skip none -> a b");
    }

    private static string[] Lines(IReadOnlyList<PlanChange> changes)
    {
        return changes.Select(change => change.ToString()).ToArray();
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Cases(string system, params string[] ids)
    {
        return new Dictionary<string, IReadOnlyList<string>> { [system] = ids };
    }

    private static PlannedTest With(PlannedTest test, PlanConstraints constraints)
    {
        return test with { Constraints = constraints };
    }
}
