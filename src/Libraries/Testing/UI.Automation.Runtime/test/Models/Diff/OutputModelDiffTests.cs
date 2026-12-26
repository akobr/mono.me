using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The comparison of two recordings of one test as the report has it: each difference once, at its first step, with what
// counts and what does not. Which step is which and which lines differ is the matter of ComparisonConformanceTests, whose
// vectors the recording player runs too.
public sealed class OutputModelDiffTests
{
    private const string ByNumber = "the steps are paired by their numbers: ";

    private static readonly string[] Table = ["- heading \"Keys\"", "- table:", "  - row \"rst.common\"", "  - row \"rst.crm\"", "- button \"New\""];

    [Fact]
    public void Compare_IsSame_ForTheSameModel()
    {
        OutputStep[] steps =
        [
            DiffData.Step(0, null, "Preparation", ("sform story set <rst>", DiffData.Command(0, "  1 │ {"))),
            DiffData.Step(2, 2, "Restore", ("sform story schema annotation restore <rst>", DiffData.Command(0, "Restored v1 as v3."))),
        ];

        var diff = OutputModelDiff.Compare(DiffData.Recording(steps), DiffData.Recording([.. steps.Select(DiffData.Copy)]));

        diff.Same.ShouldBeTrue();
        (diff.Count, diff.PairingNote).ShouldBe((0, null));
        diff.Changes.ShouldBeEmpty();
        diff.Cuts.ShouldBeEmpty();
    }

    // Without timelines the output models alone say which step is which: by the number of the case and its occurrence, or
    // by the title of a step without a number.
    [Fact]
    public void Compare_PairsStepsWithoutTimelines_ByTheirCaseStepAndItsOccurrence_NotByTheirIndex()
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

        var diff = OutputModelDiff.Compare(new ComparedRecording(before), new ComparedRecording(after));

        diff.PairingNote.ShouldBe(ByNumber + "no timeline of either");
        diff.Changes.Select(change => (change.Kind, change.Step.Label, change.Observation, change.Path)).ShouldBe(
        [
            (OutputChangeKind.StepAdded, "Open the page", null, null),
            (OutputChangeKind.Lines, "Step 2 #2", "value", "$.value"),
        ]);
        diff.Changes[1].Removed.ShouldBe(["second"]);
        diff.Changes[1].Added.ShouldBe(["second, changed"]);
        diff.Count.ShouldBe(2);
    }

    // A timeline of one side alone, or one without steps, does not say how alike the steps are.
    [Fact]
    public void Compare_PairsStepsByTheirNumbers_WhenATimelineIsMissingOrHasNoSteps()
    {
        var step = DiffData.Step(1, 1, "Read", ("value", DiffData.Value("a")));
        var narrated = DiffData.Recording(step);
        var silent = narrated with { Timeline = narrated.Timeline! with { Steps = [] } };
        var without = narrated with { Timeline = null };

        string? NoteOf(ComparedRecording older, ComparedRecording newer)
        {
            var diff = OutputModelDiff.Compare(older, newer);
            diff.Same.ShouldBeTrue();
            return diff.PairingNote;
        }

        NoteOf(narrated, narrated).ShouldBeNull();
        NoteOf(silent, silent).ShouldBe(ByNumber + "neither timeline has steps");
        NoteOf(without, narrated).ShouldBe(ByNumber + "no timeline of the base");
        NoteOf(narrated, without).ShouldBe(ByNumber + "no timeline of the head");
        NoteOf(silent, narrated).ShouldBe(ByNumber + "the timeline of the base has no steps");
        NoteOf(narrated, silent).ShouldBe(ByNumber + "the timeline of the head has no steps");
    }

    // The case of the report before the timelines were read: one step put into a case made every step after it a change.
    [Fact]
    public void Compare_TellsAStepThatIsPutIntoTheTest_AsOneChange_AndNoneOfTheRenumberedOnes()
    {
        var older = DiffData.Recording(
            DiffData.Step(1, 1, "Open the keys of the project", ("page", DiffData.Page("- heading \"Keys\""))),
            DiffData.Step(2, 2, "Create a responsibility with a schema", ("page", DiffData.Page("- heading \"New\""))),
            DiffData.Step(3, 3, "Delete the responsibility again", ("page", DiffData.Page("- heading \"Deleted\""))));
        var newer = DiffData.Recording(
            DiffData.Step(1, 1, "Open the keys of the project", ("page", DiffData.Page("- heading \"Keys\""))),
            DiffData.Step(2, 2, "Filter the list by its owner", ("page", DiffData.Page("- heading \"Mine\"")), ("url", DiffData.Url("/keys?owner=me"))),
            DiffData.Step(3, 3, "Create a responsibility with a schema", ("page", DiffData.Page("- heading \"New\""))),
            DiffData.Step(4, 4, "Delete the responsibility again", ("page", DiffData.Page("- heading \"Deleted\""))));

        var added = OutputModelDiff.Compare(older, newer);
        var removed = OutputModelDiff.Compare(newer, older);

        added.PairingNote.ShouldBeNull();
        var change = added.Changes.ShouldHaveSingleItem();
        (change.Kind, change.Step.Label, change.Step.Title, change.PreviousStep).ShouldBe((OutputChangeKind.StepAdded, "Step 2", "Filter the list by its owner", null));
        change.Removed.ShouldBeEmpty();
        change.Added.ShouldBe(["page", "url"]);
        added.Count.ShouldBe(1);
        change = removed.Changes.ShouldHaveSingleItem();
        (change.Kind, change.Step.Label).ShouldBe((OutputChangeKind.StepRemoved, "Step 2"));
        change.Removed.ShouldBe(["page", "url"]);
        change.Added.ShouldBeEmpty();
    }

    [Fact]
    public void Compare_TellsAMovedStep_AsOneChange_WithTheStepItWas()
    {
        var first = DiffData.Step(1, 1, "Open the keys of the project", ("value", DiffData.Value("a")));
        var second = DiffData.Step(2, 2, "Create a responsibility with a schema", ("value", DiffData.Value("b")));
        var third = DiffData.Step(3, 3, "Delete the view that nobody reads", ("value", DiffData.Value("c")));

        var diff = OutputModelDiff.Compare(
            DiffData.Recording(first, second, third),
            DiffData.Recording(
                DiffData.Copy(third) with { Index = 1, CaseStep = 1 },
                DiffData.Copy(first) with { Index = 2, CaseStep = 2 },
                DiffData.Copy(second) with { Index = 3, CaseStep = 3 }));

        var change = diff.Changes.ShouldHaveSingleItem();
        (change.Kind, change.Step.Label, change.PreviousStep?.Label, change.Counts).ShouldBe((OutputChangeKind.StepMoved, "Step 1", "Step 3", true));
    }

    // Two steps of one number replace each other only when their titles, expected results and events are all others.
    [Fact]
    public void Compare_TellsAReplacedStep_AsOneChange_WithTheStepItWas()
    {
        static ComparedRecording Of(OutputStep second, string expected, string text)
        {
            var recording = DiffData.Recording(DiffData.Step(1, 1, "Open the keys of the project"), second, DiffData.Step(3, 3, "Delete the responsibility again"));
            var steps = recording.Timeline!.Steps.ToArray();
            steps[1] = steps[1] with { Expected = expected, Events = [new TimelineFile.Event("action", text, true)] };
            return recording with { Timeline = recording.Timeline with { Steps = steps } };
        }

        var diff = OutputModelDiff.Compare(
            Of(DiffData.Step(2, 2, "Click \"New\"", ("page", DiffData.Page("- a"))), "The dialog opens.", "Click the button \"New\""),
            Of(DiffData.Step(2, 2, "Press the letter N to start with an empty form", ("url", DiffData.Url("/new"))), "A form without values is on its own page", "Press \"n\""));

        var change = diff.Changes.ShouldHaveSingleItem();
        (change.Kind, change.Step.Label, change.Step.Title, change.PreviousStep?.Title).ShouldBe(
            (OutputChangeKind.StepReplaced, "Step 2", "Press the letter N to start with an empty form", "Click \"New\""));
        change.Removed.ShouldBe(["page"]);
        change.Added.ShouldBe(["url"]);
    }

    // The base of the folder mode may be a run that failed: what it did not reach says nothing about the product.
    [Fact]
    public void Compare_DoesNotCountTheSteps_ThatAFailedRecordingDidNotReach()
    {
        var first = DiffData.Step(1, 1, "Open the keys of the project");
        var last = DiffData.Step(2, 2, "Delete the responsibility again", ("page", DiffData.Page("- a")));

        var diff = OutputModelDiff.Compare(DiffData.Recording("Failed", [first]), DiffData.Recording(DiffData.Copy(first), last));

        var change = diff.Changes.ShouldHaveSingleItem();
        (change.Kind, change.Step.Label, change.Counts).ShouldBe((OutputChangeKind.StepNotReached, "Step 2", false));
        (diff.Same, diff.Count).ShouldBe((true, 0));
    }

    [Fact]
    public void Compare_ShowsTheLinesThatChanged_WithUpToThreeLinesAroundThem()
    {
        var before = DiffData.Recording(DiffData.Step(2, 2, "Restore", ("sform restore <rst>", DiffData.Command(0, "1", "2", "3", "4", "Restored v1 of the schema for '<rst>' as v3.", "5"))));
        var after = DiffData.Recording(DiffData.Step(2, 2, "Restore", ("sform restore <rst>", DiffData.Command(0, "1", "2", "3", "4", "Restored version 1 of the schema for '<rst>' as v3.", "5"))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        (change.Kind, change.Step.Label, change.Observation, change.PreviousObservation, change.Path).ShouldBe((OutputChangeKind.Lines, "Step 2", "sform restore <rst>", null, "$.stdout"));
        change.LinesBefore.ShouldBe(["2", "3", "4"]);
        change.Removed.ShouldBe(["Restored v1 of the schema for '<rst>' as v3."]);
        change.Added.ShouldBe(["Restored version 1 of the schema for '<rst>' as v3."]);
        change.LinesAfter.ShouldBe(["5"]);
        (change.Why, change.Toast, change.Counts, change.Cut).ShouldBe((null, false, true, false));
    }

    // A line around a change that changed itself is told as its own change, and not as one that stayed.
    [Fact]
    public void Compare_ShowsNoLineAroundAChange_ThatChangedItself()
    {
        ComparedRecording Of(string first, string toast, string last) => DiffData.Recording(DiffData.Step(1, 1, "Save", ("page", DiffData.Page(
            "- heading \"Keys\"",
            $"- text: {first}",
            "- region \"Notifications (F8)\":",
            "  - list:",
            $"    - listitem: {toast}",
            $"- text: {last}",
            "- button \"New\""))));

        var diff = OutputModelDiff.Compare(Of("Owner Ann", "Saved", "Three keys"), Of("Created by Bob", "Published", "Nothing is selected"));

        diff.Changes.Count.ShouldBeGreaterThan(1);
        string[] changed = [.. diff.Changes.SelectMany(change => change.Removed.Concat(change.Added))];
        diff.Changes.SelectMany(change => change.LinesBefore.Concat(change.LinesAfter)).ShouldAllBe(line => !changed.Contains(line));
        diff.Changes.SelectMany(change => change.LinesBefore).ShouldContain("- heading \"Keys\"");
        diff.Changes.SelectMany(change => change.LinesAfter).ShouldContain("- button \"New\"");
    }

    // Two names that differ only in their case are two observations, on one side and across the sides.
    [Fact]
    public void Compare_TakesNamesOfAnotherCase_AsOtherNames()
    {
        ComparedRecording Of(string name, int lower, int upper) => DiffData.Recording(DiffData.Step(1, 1, "Read",
            ("sform story get rst.a", DiffData.Value(new JsonObject { ["id"] = lower, ["ID"] = upper })),
            (name, DiffData.Value("x"))));

        var changes = OutputModelDiff.Compare(Of("answer", 1, 2), Of("Answer", 1, 3)).Changes;

        changes.Select(change => (change.Kind, change.Observation, change.Path)).ShouldBe(
        [
            (OutputChangeKind.Lines, "sform story get rst.a", "$.value.ID"),
            (OutputChangeKind.Removed, "answer", null),
            (OutputChangeKind.Added, "Answer", null),
        ],
        ignoreOrder: true);
    }

    // One change of the page is in the snapshot of every later step; it is one change, told at its first step.
    [Fact]
    public void Compare_TellsAChangeOnce_WithTheStepsThatHaveItAgain_OrNearly()
    {
        var titles = new[] { "Open the keys of the project", "Create a responsibility with a schema", "Filter the list by its owner", "Delete the view that nobody reads" };
        OutputStep[] StepsWith(params string[] lines) =>
            [.. titles.Select((title, index) => DiffData.Step(index + 1, index + 1, title, ("page", DiffData.Page([Table[0], lines[index], .. Table[1..]]))))];

        const string line = "- link \"Import the keys of another project from a file\"";
        var diff = OutputModelDiff.Compare(
            DiffData.Recording([.. titles.Select((title, index) => DiffData.Step(index + 1, index + 1, title, ("page", DiffData.Page(Table))))]),
            DiffData.Recording(StepsWith(line, line, "- link \"Import the keys of another project from a folder\"", line)));

        var change = diff.Changes.ShouldHaveSingleItem();
        change.Step.Label.ShouldBe("Step 1");
        change.Added.ShouldBe([line]);
        change.AlsoIn.Select(step => step.Label).ShouldBe(["Step 2", "Step 4"]);
        change.NearlyIn.Select(step => step.Label).ShouldBe(["Step 3"]);
        diff.Count.ShouldBe(1);
    }

    // The snapshots of two pages have nothing to say about each other.
    [Fact]
    public void Compare_TellsAnotherPageAtTheEndOfAStep_AsOneChange_WithBothAddresses()
    {
        OutputStep[] StepsAt(string address, params string[] page) =>
        [
            DiffData.Step(1, 1, "Open the keys of the project", ("page", DiffData.Page(page)), ("url", DiffData.Url(address))),
            DiffData.Step(2, 2, "Create a responsibility with a schema", ("page", DiffData.Page(page)), ("url", DiffData.Url(address))),
        ];

        var diff = OutputModelDiff.Compare(DiffData.Recording(StepsAt("/keys", "- a", "- b")), DiffData.Recording(StepsAt("/keys/<rst>", "- c")));

        var change = diff.Changes.ShouldHaveSingleItem();
        (change.Kind, change.Step.Label, change.Observation).ShouldBe((OutputChangeKind.AnotherPage, "Step 1", "url"));
        change.Removed.ShouldBe(["/keys"]);
        change.Added.ShouldBe(["/keys/<rst>"]);
        change.AlsoIn.Select(step => step.Label).ShouldBe(["Step 2"]);
    }

    // A toast is on the page or gone by the time of the snapshot.
    [Fact]
    public void Compare_DoesNotCountTheLinesOfAToast()
    {
        string[] toast = ["- region \"Notifications (F8)\":", "  - status: \"Deleted\""];

        var diff = OutputModelDiff.Compare(
            DiffData.Recording(DiffData.Step(1, 1, "Delete", ("page", DiffData.Page([.. Table, .. toast])))),
            DiffData.Recording(DiffData.Step(1, 1, "Delete", ("page", DiffData.Page(Table)))));

        var change = diff.Changes.ShouldHaveSingleItem();
        (change.Toast, change.Counts).ShouldBe((true, false));
        change.Removed.ShouldBe(toast);
        (diff.Same, diff.Count).ShouldBe((true, 0));
    }

    // A list that is sorted by the names that a run makes for its data has another order in every run.
    [Fact]
    public void Compare_DoesNotCountGeneratedNames_ThatAreOnlyInAnotherOrder_AndTellsOtherOnes()
    {
        const string older = "at-20261224-003420-knie";
        const string newer = "at-20261226-101500-abcd";
        ComparedRecording Of(string prefix, string create, params string[] rows) => DiffData.Recording(
            DiffData.Step(1, 1, "Create two responsibilities", ("sform", DiffData.Command(0, $"Created {prefix}-rst-{create}-amet."))),
            DiffData.Step(2, 2, "List them", ("sform", DiffData.Command(0, [.. rows.Select(row => $"{prefix}-rst-{row}-amet")]))));

        var ordered = OutputModelDiff.Compare(Of(older, "57bb", "11aa", "57bb"), Of(newer, "0400", "0400", "9f9f"));
        var another = OutputModelDiff.Compare(Of(older, "57bb", "57bb"), Of(newer, "0400", "9f9f"));

        ordered.Changes.ShouldAllBe(change => change.Why == OutputChangeReason.Order && !change.Counts);
        ordered.Changes.ShouldNotBeEmpty();
        ordered.Same.ShouldBeTrue();
        var change = another.Changes.ShouldHaveSingleItem();
        (change.Step.Label, change.Why, change.Counts).ShouldBe(("Step 2", OutputChangeReason.Name, true));
        change.Removed.ShouldBe([$"{older}-rst-57bb-amet"]);
        change.Added.ShouldBe([$"{newer}-rst-9f9f-amet"]);
    }

    // The lines that a recording left out may differ too: the change says so, and Cuts has also the observations without a
    // change.
    [Fact]
    public void Compare_NamesTheObservations_WhoseLinesTheRecordingCut()
    {
        static JsonObject Cut(string line) => new() { ["kind"] = "aria", ["aria"] = new JsonArray(line), ["truncated"] = 7 };

        var diff = OutputModelDiff.Compare(
            DiffData.Recording(DiffData.Step(1, 1, "Read", ("page", Cut("- a")), ("other", Cut("- c")), ("value", DiffData.Value("x")))),
            DiffData.Recording(DiffData.Step(1, 1, "Read", ("page", Cut("- b")), ("other", DiffData.Page("- c")), ("value", DiffData.Value("y")))));

        diff.Changes.Select(change => (change.Observation, change.Path, change.Cut)).ShouldBe([("page", "$.aria", true), ("value", "$.value", false)]);
        diff.Cuts.Select(cut => (cut.Step.Label, cut.Observation)).ShouldBe([("Step 1", "page"), ("Step 1", "other")]);
    }

    // The input models have the texts of the placeholders, so a value that one of the runs did not know as a placeholder
    // is no change, nor is another name of a placeholder.
    [Fact]
    public void Compare_ReadsThePlaceholders_WithTheInputModelsOfBoth()
    {
        static ComparedRecording Of(string line, string placeholders, string runId)
        {
            var test = """{ "id": "a/b/Run", "class": "Sample.Tests.SampleTests", "method": "Run", "displayName": "Run", "cases": [] }""";
            var input = InputModelFile.Read($$"""{ "schema": "{{InputModelFile.SchemaName}}", "test": {{test}}, "placeholders": { {{placeholders}} }, "run": { "runId": "{{runId}}" } }""");
            return DiffData.Recording(DiffData.Step(1, 1, "Read", ("value", DiffData.Value(line)))) with { Input = input };
        }

        var older = Of("Created <rst> in acme", "\"<rst>\": \"at-20261224-003420-knie-rst-57bb-amet\", \"<organization>\": \"acme\"", "20261224-003420-knie");
        var newer = Of("Created <disposable> in <organization>", "\"<disposable>\": \"at-20261226-101500-abcd-rst-0400-ut\", \"<organization>\": \"acme\"", "20261226-101500-abcd");

        OutputModelDiff.Compare(older, newer).Changes.ShouldBeEmpty();
        OutputModelDiff.Compare(older with { Input = null }, newer).Count.ShouldBe(1);
    }

    [Fact]
    public void Compare_PairsARenamedCommand_ByItsLeadingWords_AlsoWithALiteralKeyAsItsArgument()
    {
        var before = DiffData.Recording(DiffData.Step(1, 1, "Set", ("sform story set rst.common -p cli-tests.main", DiffData.Command(0, "Set rst.common."))));
        var after = DiffData.Recording(DiffData.Step(1, 1, "Set", ("sform story set <rst> -p <organization>.<disposable-project>", DiffData.Command(0, "Set <rst>."))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        change.Observation.ShouldBe("sform story set <rst> -p <organization>.<disposable-project>");
        change.PreviousObservation.ShouldBe("sform story set rst.common -p cli-tests.main");
        (change.Kind, change.Path).ShouldBe((OutputChangeKind.Lines, "$.stdout"));
        change.Removed.ShouldBe(["Set rst.common."]);
        change.Added.ShouldBe(["Set <rst>."]);
    }

    [Fact]
    public void Compare_NamesARenamedCommand_WhoseOutputIsTheSame_InOneChange()
    {
        var before = DiffData.Recording(DiffData.Step(1, 1, "Get", ("sform story get <rst> #2", DiffData.Command(0, "same"))));
        var after = DiffData.Recording(DiffData.Step(1, 1, "Get", ("sform story get <rst> --json", DiffData.Command(0, "same"))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        (change.Kind, change.Observation, change.PreviousObservation, change.Path).ShouldBe((OutputChangeKind.Renamed, "sform story get <rst> --json", "sform story get <rst> #2", null));
        change.Removed.ShouldBe(["sform story get <rst> #2"]);
        change.Added.ShouldBe(["sform story get <rst> --json"]);
    }

    [Fact]
    public void Compare_PairsNoCommands_OfOtherLeadingWords_NorValues()
    {
        var before = DiffData.Recording(DiffData.Step(1, 1, "Read", ("sform story get <rst>", DiffData.Command(0, "a")), ("first", DiffData.Value(1))));
        var after = DiffData.Recording(DiffData.Step(1, 1, "Read", ("sform story set <rst>", DiffData.Command(0, "a")), ("second", DiffData.Value(1))));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Kind, change.Observation)).ShouldBe(
        [
            (OutputChangeKind.Removed, "sform story get <rst>"),
            (OutputChangeKind.Added, "sform story set <rst>"),
            (OutputChangeKind.Removed, "first"),
            (OutputChangeKind.Added, "second"),
        ]);
        changes[1].Added.ShouldBe(["kind: command", "exitCode: 0", "stdout:", "  a"]);
        changes[2].Removed.ShouldBe(["kind: value", "value: 1"]);
    }

    [Fact]
    public void Compare_PairsRepeatedCommands_InTheirOrder()
    {
        var before = DiffData.Recording(DiffData.Step(1, 1, "Poll", ("sform story get rst.a", DiffData.Command(0, "1")), ("sform story get rst.b", DiffData.Command(0, "2"))));
        var after = DiffData.Recording(DiffData.Step(1, 1, "Poll", ("sform story get <rst-1>", DiffData.Command(0, "1")), ("sform story get <rst-2>", DiffData.Command(0, "2"))));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Kind, change.PreviousObservation, change.Observation, change.Path)).ShouldBe(
        [
            (OutputChangeKind.Renamed, "sform story get rst.a", "sform story get <rst-1>", null),
            (OutputChangeKind.Renamed, "sform story get rst.b", "sform story get <rst-2>", null),
        ]);
    }

    [Fact]
    public void Compare_ShowsAnInsertedObject_AsOneAddedLine()
    {
        var items = new JsonArray(new JsonObject { ["key"] = "<rst>" }, new JsonObject { ["key"] = "<unt>" });
        var more = new JsonArray(new JsonObject { ["key"] = "<rst>" }, new JsonObject { ["key"] = "<sbt>" }, new JsonObject { ["key"] = "<unt>" });
        var before = DiffData.Recording(DiffData.Step(3, 3, "List", ("annotations", DiffData.Value(items))));
        var after = DiffData.Recording(DiffData.Step(3, 3, "List", ("annotations", DiffData.Value(more))));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        change.Path.ShouldBe("$.value");
        change.LinesBefore.ShouldBe(["""{"key":"<rst>"}"""]);
        change.Removed.ShouldBeEmpty();
        change.Added.ShouldBe(["""{"key":"<sbt>"}"""]);
        change.LinesAfter.ShouldBe(["""{"key":"<unt>"}"""]);
    }

    [Fact]
    public void Compare_GoesIntoObjects_PropertyByProperty_WithTheirPaths()
    {
        var before = DiffData.Recording(DiffData.Step(1, 1, "Read", ("schema", DiffData.Value(new JsonObject { ["type"] = "object", ["a b"] = 1, ["gone"] = true }))));
        var after = DiffData.Recording(DiffData.Step(1, 1, "Read", ("schema", DiffData.Value(new JsonObject { ["type"] = "string", ["a b"] = 1 }))));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Path, string.Join("|", change.Removed), string.Join("|", change.Added))).ShouldBe(
        [
            ("$.value.type", "object", "string"),
            ("$.value.gone", "true", string.Empty),
        ]);
        Observations.PathOf("$", "a b").ShouldBe("$['a b']");
        Observations.PathOf("$", "it's").ShouldBe("$['it\\'s']");
    }

    [Fact]
    public void Compare_TakesAMissingStream_AsAnEmptyOne_AndAChangedKind_AsOneChange()
    {
        var withStderr = DiffData.Command(1, "out");
        withStderr["stderr"] = new JsonArray();
        var before = DiffData.Recording(DiffData.Step(1, 1, "Run", ("sform run", DiffData.Command(1, "out")), ("page", DiffData.Value("x"))));
        var after = DiffData.Recording(DiffData.Step(1, 1, "Run", ("sform run", withStderr), ("page", new JsonObject { ["kind"] = "aria", ["error"] = "TimeoutException: 2 s." })));

        var change = OutputModelDiff.Compare(before, after).Changes.ShouldHaveSingleItem();

        (change.Kind, change.Observation, change.Path).ShouldBe((OutputChangeKind.AnotherKind, "page", null));
        change.Removed.ShouldBe(["kind: value", "value: x"]);
        change.Added.ShouldBe(["kind: aria", "error: TimeoutException: 2 s."]);
    }

    [Fact]
    public void Compare_KeepsTheOrderOfTheHead_WithTheBasesOwnStepsWhereTheyWere()
    {
        var before = new ComparedRecording(DiffData.Model(DiffData.Step(1, 1, "One"), DiffData.Step(2, 2, "Two", ("v", DiffData.Value(2))), DiffData.Step(3, 3, "Three")));
        var after = new ComparedRecording(DiffData.Model(DiffData.Step(1, 1, "One"), DiffData.Step(2, 3, "Three"), DiffData.Step(3, 4, "Four")));

        var changes = OutputModelDiff.Compare(before, after).Changes;

        changes.Select(change => (change.Kind, change.Step.Label)).ShouldBe([(OutputChangeKind.StepRemoved, "Step 2"), (OutputChangeKind.StepAdded, "Step 4")]);
        changes[0].Removed.ShouldBe(["v"]);
    }

    // A test that is not narrated has a timeline without steps; its output is of the preparation, which has no row in the
    // player then.
    [Fact]
    public void Compare_ComparesThePreparation_OfATestWithoutSteps()
    {
        var empty = new TimelineFile(new TimelineFile.RunFacts(null, null, null, null), "Passed", [], []);
        ComparedRecording Of(string value) => new(DiffData.Model(DiffData.Step(0, null, "Preparation", ("value", DiffData.Value(value)))), empty);

        var diff = OutputModelDiff.Compare(Of("a"), Of("b"));

        diff.Changes.ShouldHaveSingleItem().Step.Label.ShouldBe("Preparation");
        diff.PairingNote.ShouldBeNull();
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
        Observations.LeadingWords(name).ShouldBe(expected);
    }
}
