using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using static _42.Testing.UI.Automation.Runtime.UnitTests.Planning.PlanExamples;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Planning;

public sealed class RunPlanFileTests
{
    private static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");
    private static readonly string RunDirectory = MockUnixSupport.Path(@"C:\suite\bin\TestResults\artifacts\20261221-101500-abcd");
    private static readonly string PlanPath = MockUnixSupport.Path(@"C:\suite\bin\TestResults\artifacts\20261221-101500-abcd\plan.json");

    private readonly MockFileSystem files = new();
    private readonly ListLogger logger = new();

    // The example of the reference and the guide is what the writer writes, and reads back as the same content.
    [Fact]
    public void Write_WritesTheExample_AsTheCommittedFixture_AndReadGivesItBack()
    {
        var path = RunPlanFile.Write(files, RunDirectory, Example());

        path.ShouldBe(PlanPath);
        files.File.ReadAllText(path).ShouldBe(Fixture("plan.json"));
        Text(RunPlanFile.Read(files, path)).ShouldBe(Text(Example()));
    }

    [Fact]
    public void Write_LeavesNoTemporaryFile_ReplacesAPlanThatIsThere_AndEndsEveryLineWithLf()
    {
        files.AddFile(PlanPath, new MockFileData("old"));

        RunPlanFile.Write(files, RunDirectory, Example());

        files.FileExists(PlanPath + ".tmp").ShouldBeFalse();
        var bytes = files.File.ReadAllBytes(PlanPath);
        bytes[0].ShouldBe((byte)'{');
        var text = Encoding.UTF8.GetString(bytes);
        text.ShouldNotContain("\r");
        text.ShouldEndWith("}\n");
        files.Directory.GetFiles(RunDirectory).ShouldBe([PlanPath]);
    }

    [Fact]
    public void Write_CreatesTheRunDirectory_AndSortsAPlanThatIsNotCanonical()
    {
        var plan = new RunPlan("other", "Suite", [Test("b"), Test("a") with { Categories = ["Z", "A"] }], Filter: string.Empty);

        RunPlanFile.Write(files, RunDirectory, plan);

        var read = RunPlanFile.Read(files, PlanPath);
        read.Schema.ShouldBe(RunPlan.SchemaName);
        read.Filter.ShouldBeNull();
        read.Tests.Select(test => test.Id).ShouldBe(["a", "b"]);
        read.Tests[0].Categories.ShouldBe(["A", "Z"]);
    }

    // A plan edited by hand compares as one the writer wrote.
    [Fact]
    public void Read_SortsAPlanWhoseTestsAreNotSorted()
    {
        files.AddFile(PlanPath, new MockFileData($$"""
            {
              "schema": "{{RunPlan.SchemaName}}",
              "suite": "Suite",
              "tests": [
                { "id": "b", "categories": [ "Z", "A" ], "cases": { "Testiny": [ "492", "491" ] }, "reported": true },
                { "id": "a", "categories": [], "cases": {}, "reported": false, "constraints": { "notInParallel": [ { "keys": [ "y", "x" ] } ] } }
              ]
            }
            """));

        var plan = RunPlanFile.Read(files, PlanPath);

        plan.Tests.Select(test => test.Id).ShouldBe(["a", "b"]);
        plan.Tests[0].Reported.ShouldBeFalse();
        plan.Tests[0].Constraints.ShouldNotBeNull().NotInParallel.ShouldNotBeNull().ShouldHaveSingleItem().Keys.ShouldBe(["x", "y"]);
        plan.Tests[1].Categories.ShouldBe(["A", "Z"]);
        plan.Tests[1].Cases["Testiny"].ShouldBe(["491", "492"]);
        plan.Filter.ShouldBeNull();
        plan.Seed.ShouldBeNull();
    }

    // The member of the shared fixtures is optional: a plan reads back with it and without it.
    [Fact]
    public void Read_GivesBackTheFixturesOfATest_AndNoneWithoutTheMember()
    {
        var plan = Plan(Test("a") with { Fixtures = ["views", "annotation-queries"] }, Test("b"));

        RunPlanFile.Write(files, RunDirectory, plan);
        var read = RunPlanFile.Read(files, PlanPath);

        read.Tests[0].Fixtures.ShouldBe(["annotation-queries", "views"]);
        read.Tests[1].Fixtures.ShouldBeNull();
        RunPlan.Compare(plan, read).ShouldBeEmpty();
        files.File.ReadAllText(PlanPath).Split("\"fixtures\"").Length.ShouldBe(2);
    }

    [Fact]
    public void Read_NamesAMissingFile()
    {
        var exception = Should.Throw<FileNotFoundException>(() => RunPlanFile.Read(files, PlanPath));

        exception.Message.ShouldBe($"The plan {PlanPath} does not exist.");
    }

    [Fact]
    public void Read_RefusesAFileThatIsNotJson()
    {
        files.AddFile(PlanPath, new MockFileData("{ \"schema\": "));

        var exception = Should.Throw<InvalidDataException>(() => RunPlanFile.Read(files, PlanPath));

        exception.Message.ShouldStartWith($"{PlanPath} is not a plan of a run: ");
        exception.InnerException.ShouldBeAssignableTo<System.Text.Json.JsonException>();
    }

    // The schema is checked first, so another schema is named whatever members it has.
    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.plan.v2", "items": [] }""", "42.ui-automation.plan.v2")]
    [InlineData("""{ "suite": "Suite", "tests": [] }""", "none")]
    [InlineData("""{ "schema": null, "suite": "Suite", "tests": [] }""", "none")]
    [InlineData("""{ "schema": 2 }""", "2")]
    [InlineData("""{ "Schema": "42.ui-automation.plan.v1", "suite": "Suite", "tests": [] }""", "none")]
    [InlineData("""[ { "schema": "42.ui-automation.plan.v1" } ]""", "none")]
    [InlineData("null", "none")]
    public void Read_RefusesAnotherSchema_OrNone(string json, string schema)
    {
        files.AddFile(PlanPath, new MockFileData(json));

        var exception = Should.Throw<InvalidDataException>(() => RunPlanFile.Read(files, PlanPath));

        exception.Message.ShouldBe($"{PlanPath} has the schema '{schema}', and this version reads '42.ui-automation.plan.v1'.");
    }

    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "tests": [] }""", "suite")]
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "suite": "Suite", "tests": [ { "id": "a", "categories": [], "cases": {} } ] }""", "reported")]
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "suite": "Suite", "tests": [ { "id": "a", "cases": {}, "reported": true } ] }""", "categories")]
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "suite": null, "tests": [] }""", "suite")]
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "suite": "Suite", "seed": { "value": 1 }, "tests": [] }""", "fixed")]

    // The names are matched as the writer writes them, like schema: another case is an unknown member.
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "Suite": "Suite", "tests": [] }""", "'suite'")]
    [InlineData("""{ "schema": "42.ui-automation.plan.v1", "suite": "Suite", "tests": [ { "Id": "a", "categories": [], "cases": {}, "reported": true } ] }""", "'id'")]
    public void Read_RefusesAMissingMember_OrANullThatIsNotAllowed(string json, string member)
    {
        files.AddFile(PlanPath, new MockFileData(json));

        var exception = Should.Throw<InvalidDataException>(() => RunPlanFile.Read(files, PlanPath));

        exception.Message.ShouldStartWith($"{PlanPath} is not a plan of a run: ");
        exception.Message.ShouldContain(member);
    }

    [Theory]
    [InlineData("""[ { "id": "a", "categories": [], "cases": {}, "reported": true }, { "id": "a", "categories": [], "cases": {}, "reported": true } ]""", "Two tests of the run have the id 'a', so a plan cannot tell them apart.")]
    [InlineData("""[ { "id": "a", "categories": [ null ], "cases": {}, "reported": true } ]""", "The list 'categories' of the test 'a' holds a null.")]
    [InlineData("""[ null ]""", "The list 'tests' of the plan holds a null.")]
    [InlineData("""[ { "id": "a", "categories": [], "cases": {}, "reported": true, "fixtures": [ "annotation-queries", null ] } ]""", "The list 'fixtures' of the test 'a' holds a null.")]
    public void Read_RefusesWhatCreateRefuses_WithItsMessage(string tests, string message)
    {
        files.AddFile(PlanPath, new MockFileData($$"""{ "schema": "{{RunPlan.SchemaName}}", "suite": "Suite", "tests": {{tests}} }"""));

        var exception = Should.Throw<InvalidDataException>(() => RunPlanFile.Read(files, PlanPath));

        exception.Message.ShouldBe($"{PlanPath} is not a plan of a run: {message}");
    }

    // A new member keeps the schema's version.
    [Fact]
    public void Read_IgnoresAnUnknownMember()
    {
        files.AddFile(PlanPath, new MockFileData($$"""
            { "schema": "{{RunPlan.SchemaName}}", "suite": "Suite", "later": { "x": 1 }, "tests": [ { "id": "a", "categories": [], "cases": {}, "reported": true, "levels": [ 1 ] } ] }
            """));

        RunPlanFile.Read(files, PlanPath).Tests.ShouldHaveSingleItem().Id.ShouldBe("a");
    }

    [Fact]
    public void WriteForRun_WritesThePlan_AndLogsItsPath()
    {
        var path = RunPlanFile.WriteForRun(Settings(), Example(), RunDirectory, files, logger);

        path.ShouldBe(PlanPath);
        files.FileExists(PlanPath).ShouldBeTrue();
        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Information, $"Plan of the run: {PlanPath}"));
    }

    [Fact]
    public void WriteForRun_SaysThatThePlanIsTheSame_AsTheOneToCompareWith()
    {
        var other = MockUnixSupport.Path(@"C:\main\plan.json");
        RunPlanFile.Write(files, MockUnixSupport.Path(@"C:\main"), Example());

        RunPlanFile.WriteForRun(Settings(other), Example(), RunDirectory, files, logger);

        logger.Entries.Select(entry => entry.Text).ShouldBe([$"Plan of the run: {PlanPath}", $"The plan is the same as {other}."]);
    }

    [Fact]
    public void WriteForRun_ListsHowThePlanDiffers_FromTheOneToCompareWith_RelativeToTheBaseDirectory()
    {
        RunPlanFile.Write(files, MockUnixSupport.Path(@"C:\suite\bin\main"), Plan(Test("a"), Test("b")));

        var path = RunPlanFile.WriteForRun(Settings("main/plan.json"), Plan(Test("b") with { Variant = "type" }, Test("c")), RunDirectory, files, logger);

        path.ShouldBe(PlanPath);
        var other = MockUnixSupport.Path(@"C:\suite\bin\main\plan.json");
        logger.Entries[1].ShouldBe((LogLevel.Information, string.Join(
            Environment.NewLine,
            $"The plan differs from {other}, 3 change(s):",
            "- a",
            "~ b: variant none -> type",
            "+ c")));
    }

    [Fact]
    public void WriteForRun_WarnsAboutAPlanToCompareWith_ThatIsMissingOrBroken()
    {
        var missing = MockUnixSupport.Path(@"C:\main\plan.json");
        var broken = MockUnixSupport.Path(@"C:\main\broken.json");
        files.AddFile(broken, new MockFileData("""{ "schema": "42.ui-automation.results.v1" }"""));

        RunPlanFile.WriteForRun(Settings(missing), Example(), RunDirectory, files, logger).ShouldBe(PlanPath);
        RunPlanFile.WriteForRun(Settings(broken), Example(), RunDirectory, files, logger).ShouldBe(PlanPath);

        logger.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Text).ShouldBe([
            $"The plan was not compared with {missing}: The plan {missing} does not exist.",
            $"The plan was not compared with {broken}: {broken} has the schema '42.ui-automation.results.v1', and this version reads '42.ui-automation.plan.v1'.",
        ]);
    }

    [Fact]
    public void WriteForRun_WarnsAndReturnsNull_WhenTheFileSystemThrows()
    {
        var failing = new Mock<IFileSystem>();
        failing.Setup(fileSystem => fileSystem.Directory).Throws(new IOException("The disk is full."));

        var path = RunPlanFile.WriteForRun(Settings(), Example(), RunDirectory, failing.Object, logger);

        path.ShouldBeNull();
        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Warning, "The plan of the run was not written: The disk is full."));
    }

    [Fact]
    public void WriteForRun_WarnsAndReturnsNull_ForAPlanThatCreateRefuses()
    {
        var plan = new RunPlan(RunPlan.SchemaName, "Suite", [Test("a"), Test("a")]);

        RunPlanFile.WriteForRun(Settings(), plan, RunDirectory, files, logger).ShouldBeNull();

        logger.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Warning, "The plan of the run was not written: Two tests of the run have the id 'a', so a plan cannot tell them apart."));
        files.FileExists(PlanPath).ShouldBeFalse();
    }

    private static UiAutomationSettings Settings(string? comparePlan = null)
    {
        return new UiAutomationSettings(new ConfigurationBuilder().Build(), BaseDirectory)
        {
            Execution = new ExecutionSettings { ComparePlan = comparePlan },
        };
    }
}
