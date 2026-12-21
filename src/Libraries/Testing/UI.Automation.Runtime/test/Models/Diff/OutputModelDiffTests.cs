using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The comparison of two output models of one test: steps by number and occurrence, observations by name, renamed
// commands by their leading words, values property by property and arrays as lines.
public sealed class OutputModelDiffTests
{
    [Fact]
    public void Compare_IsSame_ForTheSameModel()
    {
        var model = DiffData.Model(
            DiffData.Step(0, null, "Preparation", ("sform story set <rst>", DiffData.Command(0, "  1 │ {"))),
            DiffData.Step(2, 2, "Restore", ("sform story schema annotation restore <rst>", DiffData.Command(0, "Restored v1 as v3."))));

        var diff = OutputModelDiff.Compare(model, DiffData.Model([.. model.Steps.Select(DiffData.Copy)]));

        diff.Same.ShouldBeTrue();
        diff.Changes.ShouldBeEmpty();
    }

    [Fact]
    public void Compare_PairsSteps_ByTheirCaseStepAndItsOccurrence_NotByTheirIndex()
    {
        var before = DiffData.Model(
            DiffData.Step(1, 2, "Read", ("value", DiffData.Value("first"))),
            DiffData.Step(2, 2, "Read", ("value", DiffData.Value("second"))),
            DiffData.Step(3, 3, "Check", ("value", DiffData.Value("third"))));
        var after = DiffData.Model(
            DiffData.Step(1, null, "Open the page"),
            DiffData.Step(2, 2, "Read", ("value", DiffData.Value("first"))),
            DiffData.Step(3, 2, "Read", ("value", DiffData.Value("second, changed"))),
            DiffData.Step(4, 3, "Check", ("value", DiffData.Value("third"))));

        var diff = OutputModelDiff.Compare(before, after);

        diff.Changes.Count.ShouldBe(2);
        diff.Changes[0].ShouldBe(new OutputChange(OutputChangeKind.Added, "Open the page", null, null, null, [], []), DiffData.ChangeComparer);
        diff.Changes[1].ShouldBe(new OutputChange(OutputChangeKind.Changed, "Step 2 #2", "value", null, "$.value", ["second"], ["second, changed"]), DiffData.ChangeComparer);
    }

    [Fact]
    public void Compare_ShowsALineThatChanged_AsTheWholeStreamOfEachSide()
    {
        var before = DiffData.Model(DiffData.Step(2, 2, "Restore", ("sform restore <rst>", DiffData.Command(0, "Restoring", "Restored v1 of the schema for '<rst>' as v3."))));
        var after = DiffData.Model(DiffData.Step(2, 2, "Restore", ("sform restore <rst>", DiffData.Command(0, "Restoring", "Restored version 1 of the schema for '<rst>' as v3."))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        (change.Kind, change.Step, change.Observation, change.PreviousObservation, change.Path).ShouldBe((OutputChangeKind.Changed, "Step 2", "sform restore <rst>", (string?)null, (string?)"$.stdout"));
        change.Before.ShouldBe(["Restoring", "Restored v1 of the schema for '<rst>' as v3."]);
        change.After.ShouldBe(["Restoring", "Restored version 1 of the schema for '<rst>' as v3."]);
    }

    [Fact]
    public void Compare_PairsARenamedCommand_ByItsLeadingWords_AlsoWithALiteralKeyAsItsArgument()
    {
        var before = DiffData.Model(DiffData.Step(1, 1, "Set", ("sform story set rst.common -p cli-tests.main", DiffData.Command(0, "Set rst.common."))));
        var after = DiffData.Model(DiffData.Step(1, 1, "Set", ("sform story set <rst> -p <organization>.<disposable-project>", DiffData.Command(0, "Set <rst>."))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        change.Observation.ShouldBe("sform story set <rst> -p <organization>.<disposable-project>");
        change.PreviousObservation.ShouldBe("sform story set rst.common -p cli-tests.main");
        (change.Path, change.Before, change.After).ShouldBe(("$.stdout", (IReadOnlyList<string>)["Set rst.common."], (IReadOnlyList<string>)["Set <rst>."]), DiffData.ValueComparer);
    }

    [Fact]
    public void Compare_NamesARenamedCommand_WhoseOutputIsTheSame_InOneChange()
    {
        var before = DiffData.Model(DiffData.Step(1, 1, "Get", ("sform story get <rst> #2", DiffData.Command(0, "same"))));
        var after = DiffData.Model(DiffData.Step(1, 1, "Get", ("sform story get <rst> --json", DiffData.Command(0, "same"))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        change.ShouldBe(new OutputChange(OutputChangeKind.Changed, "Step 1", "sform story get <rst> --json", "sform story get <rst> #2", null, ["sform story get <rst> #2"], ["sform story get <rst> --json"]), DiffData.ChangeComparer);
    }

    [Fact]
    public void Compare_PairsNoCommands_OfOtherLeadingWords_NorValues()
    {
        var before = DiffData.Model(DiffData.Step(1, 1, "Read", ("sform story get <rst>", DiffData.Command(0, "a")), ("first", DiffData.Value(1))));
        var after = DiffData.Model(DiffData.Step(1, 1, "Read", ("sform story set <rst>", DiffData.Command(0, "a")), ("second", DiffData.Value(1))));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Kind, change.Observation)).ShouldBe(
        [
            (OutputChangeKind.Removed, "sform story get <rst>"),
            (OutputChangeKind.Added, "sform story set <rst>"),
            (OutputChangeKind.Removed, "first"),
            (OutputChangeKind.Added, "second"),
        ]);
        changes[1].After.ShouldBe(["kind: command", "exitCode: 0", "stdout:", "  a"]);
        changes[2].Before.ShouldBe(["kind: value", "value: 1"]);
    }

    [Fact]
    public void Compare_PairsRepeatedCommands_InTheirOrder()
    {
        var before = DiffData.Model(DiffData.Step(1, 1, "Poll", ("sform story get rst.a", DiffData.Command(0, "1")), ("sform story get rst.b", DiffData.Command(0, "2"))));
        var after = DiffData.Model(DiffData.Step(1, 1, "Poll", ("sform story get <rst-1>", DiffData.Command(0, "1")), ("sform story get <rst-2>", DiffData.Command(0, "2"))));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.PreviousObservation, change.Observation, change.Path)).ShouldBe(
        [
            ("sform story get rst.a", "sform story get <rst-1>", (string?)null),
            ("sform story get rst.b", "sform story get <rst-2>", null),
        ]);
    }

    [Fact]
    public void Compare_ShowsAnInsertedObject_AsOneAddedLine()
    {
        var items = new JsonArray(new JsonObject { ["key"] = "<rst>" }, new JsonObject { ["key"] = "<unt>" });
        var more = new JsonArray(new JsonObject { ["key"] = "<rst>" }, new JsonObject { ["key"] = "<sbt>" }, new JsonObject { ["key"] = "<unt>" });
        var before = DiffData.Model(DiffData.Step(3, 3, "List", ("annotations", DiffData.Value(items))));
        var after = DiffData.Model(DiffData.Step(3, 3, "List", ("annotations", DiffData.Value(more))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        change.Path.ShouldBe("$.value");
        change.Before.ShouldBe(["""{"key":"<rst>"}""", """{"key":"<unt>"}"""]);
        LineDiff.Of(change.Before, change.After).ShouldBe(["""  {"key":"<rst>"}""", """+ {"key":"<sbt>"}""", """  {"key":"<unt>"}"""]);
    }

    [Fact]
    public void Compare_GoesIntoObjects_PropertyByProperty_WithTheirPaths()
    {
        var before = DiffData.Model(DiffData.Step(1, 1, "Read", ("schema", DiffData.Value(new JsonObject { ["type"] = "object", ["a b"] = 1, ["gone"] = true }))));
        var after = DiffData.Model(DiffData.Step(1, 1, "Read", ("schema", DiffData.Value(new JsonObject { ["type"] = "string", ["a b"] = 1 }))));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Path, string.Join("|", change.Before), string.Join("|", change.After))).ShouldBe(
        [
            ("$.value.type", "object", "string"),
            ("$.value.gone", "true", string.Empty),
        ]);
        OutputModelDiff.PathOf("$", "a b").ShouldBe("$['a b']");
        OutputModelDiff.PathOf("$", "it's").ShouldBe("$['it\\'s']");
    }

    [Fact]
    public void Compare_TakesAMissingStream_AsAnEmptyOne_AndAChangedKind_AsOneChange()
    {
        var withStderr = DiffData.Command(1, "out");
        withStderr["stderr"] = new JsonArray();
        var before = DiffData.Model(DiffData.Step(1, 1, "Run", ("sform run", DiffData.Command(1, "out")), ("page", DiffData.Value("x"))));
        var after = DiffData.Model(DiffData.Step(1, 1, "Run", ("sform run", withStderr), ("page", new JsonObject { ["kind"] = "aria", ["error"] = "TimeoutException: 2 s." })));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        (change.Observation, change.Path).ShouldBe(("page", (string?)null));
        change.Before.ShouldBe(["kind: value", "value: x"]);
        change.After.ShouldBe(["kind: aria", "error: TimeoutException: 2 s."]);
    }

    [Fact]
    public void Compare_KeepsTheOrderOfTheHead_WithTheBasesOwnStepsWhereTheyWere()
    {
        var before = DiffData.Model(DiffData.Step(1, 1, "One"), DiffData.Step(2, 2, "Two", ("v", DiffData.Value(2))), DiffData.Step(3, 3, "Three"));
        var after = DiffData.Model(DiffData.Step(1, 1, "One"), DiffData.Step(2, 3, "Three"), DiffData.Step(3, 4, "Four"));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Kind, change.Step)).ShouldBe([(OutputChangeKind.Removed, "Step 2"), (OutputChangeKind.Added, "Step 4")]);
        changes[0].Before.ShouldBe(["v"]);
    }

    [Theory]
    [InlineData("sform story set <rst> -p <organization>.<project>", "sform story set")]
    [InlineData("sform story set rst.common", "sform story set")]
    [InlineData("sform story schema annotation restore <rst> --version 1 -f #2", "sform story schema annotation restore")]
    [InlineData("sform account points grant user_01", "sform account points grant")]
    [InlineData("sform --version", "sform")]
    [InlineData("/usr/bin/sform story", "")]
    public void LeadingWords_AreTheWordsBeforeTheFirstOtherOne(string name, string expected)
    {
        OutputModelDiff.LeadingWords(name).ShouldBe(expected);
    }
}
