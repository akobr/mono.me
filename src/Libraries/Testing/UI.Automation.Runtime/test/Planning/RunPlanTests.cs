using _42.Testing.UI.Automation.Runtime.Planning;
using static _42.Testing.UI.Automation.Runtime.UnitTests.Planning.PlanExamples;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Planning;

// The tests compare the written text, because == compares the lists of two plans by reference.
public sealed class RunPlanTests
{
    [Fact]
    public void Create_GivesTheSamePlan_ForAnyOrderOfTheTestsCategoriesSystemsKeysAndCaseIds()
    {
        var one = RunPlan.Create("Suite", null, null, [
            new PlannedTest(
                "b",
                ["Terminal", "Area-SignIn"],
                new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = ["492", "491"], ["Repository"] = ["SCH-TYP-06"] },
                Reported: true,
                Constraints: new PlanConstraints(
                    NotInParallel: [new PlanExclusion(["file", "db"], 3), new PlanExclusion([])],
                    ParallelGroups: [new PlanGroup("z", 1), new PlanGroup("a", 2)],
                    DependsOn: ["y", "x"])),
            Test("a"),
        ]);
        var other = RunPlan.Create("Suite", null, null, [
            Test("a"),
            new PlannedTest(
                "b",
                ["Area-SignIn", "Terminal"],
                new Dictionary<string, IReadOnlyList<string>> { ["Repository"] = ["SCH-TYP-06"], ["Testiny"] = ["491", "492"] },
                Reported: true,
                Constraints: new PlanConstraints(
                    NotInParallel: [new PlanExclusion([]), new PlanExclusion(["db", "file"], 3)],
                    ParallelGroups: [new PlanGroup("a", 2), new PlanGroup("z", 1)],
                    DependsOn: ["x", "y"])),
        ]);

        Text(other).ShouldBe(Text(one));
        one.Tests.Select(test => test.Id).ShouldBe(["a", "b"]);
        var b = one.Tests[1];
        b.Categories.ShouldBe(["Area-SignIn", "Terminal"]);
        b.Cases.Keys.ShouldBe(["Repository", "Testiny"]);
        b.Cases["Testiny"].ShouldBe(["491", "492"]);
        var constraints = b.Constraints.ShouldNotBeNull();
        constraints.NotInParallel.ShouldNotBeNull().Select(exclusion => string.Join("+", exclusion.Keys)).ShouldBe([string.Empty, "db+file"]);
        constraints.ParallelGroups.ShouldNotBeNull().Select(group => group.Name).ShouldBe(["a", "z"]);
        constraints.DependsOn.ShouldBe(["x", "y"]);
    }

    [Fact]
    public void Create_SetsTheSchema_AndMakesAnEmptyFilterNull()
    {
        var plan = new RunPlan("other", "Suite", [], Filter: "x");

        var created = RunPlan.Create(plan.Suite, " ", new PlanSeed(7, Fixed: false), plan.Tests);

        created.Schema.ShouldBe(RunPlan.SchemaName);
        created.Filter.ShouldBeNull();
        created.Seed.ShouldBe(new PlanSeed(7, Fixed: false));
        RunPlan.Create("Suite", "/**[Category=Elementary]", null, []).Filter.ShouldBe("/**[Category=Elementary]");
    }

    [Fact]
    public void Create_KeepsAnIdOnceInItsList_AndLeavesOutASystemWithoutIds_AndConstraintsWithoutAny()
    {
        var plan = Plan(new PlannedTest(
            "a",
            ["Elementary", "Elementary"],
            new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = ["491", "491"], ["Repository"] = [] },
            Reported: false,
            Constraints: new PlanConstraints(NotInParallel: [], ParallelGroups: [], DependsOn: [])));

        var test = plan.Tests.ShouldHaveSingleItem();
        test.Categories.ShouldBe(["Elementary"]);
        test.Cases.Keys.ShouldBe(["Testiny"]);
        test.Cases["Testiny"].ShouldBe(["491"]);
        test.Constraints.ShouldBeNull();
        Text(plan).ShouldNotContain("constraints");
    }

    // The keys of the shared fixtures a test reads: sorted, each once, and an empty list is none, so it is not in the file.
    [Fact]
    public void Create_SortsTheFixturesOfATest_AndLeavesOutAnEmptyList()
    {
        var plan = Plan(
            Test("a") with { Fixtures = ["views", "annotation-queries", "views"] },
            Test("b") with { Fixtures = [] });

        plan.Tests[0].Fixtures.ShouldBe(["annotation-queries", "views"]);
        plan.Tests[1].Fixtures.ShouldBeNull();
        Text(plan).ShouldContain("""
                  "fixtures": [
                    "annotation-queries",
                    "views"
                  ]
            """.ReplaceLineEndings("\n"));
        Text(Plan(Test("b") with { Fixtures = [] })).ShouldNotContain("fixtures");
    }

    [Fact]
    public void Create_RefusesTwoTestsWithOneId()
    {
        var exception = Should.Throw<ArgumentException>(() => Plan(Test("a"), Test("b"), Test("a")));

        exception.Message.ShouldBe("Two tests of the run have the id 'a', so a plan cannot tell them apart.");
    }

    [Fact]
    public void Create_RefusesANullInAList_AndNamesTheList()
    {
        Should.Throw<ArgumentException>(() => Plan(Test("a"), null!)).Message.ShouldBe("The list 'tests' of the plan holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Categories = ["Elementary", null!] })).Message
            .ShouldBe("The list 'categories' of the test 'a' holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Cases = new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = [null!] } })).Message
            .ShouldBe("The list 'cases Testiny' of the test 'a' holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Cases = new Dictionary<string, IReadOnlyList<string>> { ["Testiny"] = null! } })).Message
            .ShouldBe("The test 'a' has no 'cases Testiny'.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Constraints = new PlanConstraints(NotInParallel: [null!]) })).Message
            .ShouldBe("The list 'notInParallel' of the test 'a' holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Constraints = new PlanConstraints(NotInParallel: [new PlanExclusion([null!])]) })).Message
            .ShouldBe("The list 'notInParallel keys' of the test 'a' holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Constraints = new PlanConstraints(ParallelGroups: [null!]) })).Message
            .ShouldBe("The list 'parallelGroups' of the test 'a' holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Constraints = new PlanConstraints(DependsOn: [null!]) })).Message
            .ShouldBe("The list 'dependsOn' of the test 'a' holds a null.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Fixtures = ["annotation-queries", null!] })).Message
            .ShouldBe("The list 'fixtures' of the test 'a' holds a null.");
    }

    // The writer would leave the name out, and the reader would refuse the file it wrote.
    [Fact]
    public void Create_RefusesAGroupOrALimiterWithoutAName()
    {
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Constraints = new PlanConstraints(ParallelGroups: [new PlanGroup(null!, 0)]) })).Message
            .ShouldBe("The test 'a' has a parallel group without a name.");
        Should.Throw<ArgumentException>(() => Plan(Test("a") with { Constraints = new PlanConstraints(Limiter: new PlanLimiter(null!, 5)) })).Message
            .ShouldBe("The test 'a' has a limiter without a name.");
    }

    [Fact]
    public void TheExample_IsWrittenInTheOrderOfTheReference()
    {
        var text = Text(Example());

        text.IndexOf("\"schema\"", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("\"suite\"", StringComparison.Ordinal));
        text.IndexOf("\"seed\"", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("\"tests\"", StringComparison.Ordinal));
        text.IndexOf(SchemaRestore, StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf(Register, StringComparison.Ordinal));
        text.ShouldNotContain("\"model\"");
        text.ShouldNotContain("\"fixtures\"");
        text.ShouldNotContain("null");
    }
}
