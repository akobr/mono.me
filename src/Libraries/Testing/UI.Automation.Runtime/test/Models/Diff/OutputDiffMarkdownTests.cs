using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The Markdown of an output diff: the counts, the notes, one entry per difference with its steps, names in code, fences
// longer than their content's backticks, and each limit.
public sealed class OutputDiffMarkdownTests
{
    [Fact]
    public void Render_ShowsAChangedTest_WithItsNamesInCode_AndTheLinesAroundTheChange()
    {
        var change = Lines(2, "sform story schema annotation restore <rst> --version 1 -f", ["Restored v1 of the schema for '<rst>' as v3."], ["Restored version 1 of the schema for '<rst>' as v3."]) with
        {
            Path = "$.stdout",
            LinesBefore = ["Restoring"],
            LinesAfter = ["  1 │ {"],
        };
        var report = Report(Entry("SchemaRestoreTests.Schema_Restore", "annotation", "489", [change]));

        var text = OutputDiffMarkdown.Render(report);

        text.ShouldBe("""
            1 output compared: 1 changed.

            <details><summary><code>SchemaRestoreTests.Schema_Restore</code> (annotation) · case 489 · 1 change</summary>

            Compared with `case-489-20261214-1a2b3c4-annotation`.

            **Step 2** · `sform story schema annotation restore <rst> --version 1 -f` · `$.stdout`

            ```diff
              Restoring
            - Restored v1 of the schema for '<rst>' as v3.
            + Restored version 1 of the schema for '<rst>' as v3.
                1 │ {
            ```

            </details>


            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Render_HtmlEncodesTheSummary_AndPutsATitleWithAPlaceholderInCode()
    {
        var added = new OutputChange(OutputChangeKind.Added, new OutputChangeStep(1, null, 1, "Open <org>")) { Observation = "url", Added = ["kind: url", "url: /orgs/<org>"] };
        var renamed = new OutputChange(OutputChangeKind.Renamed, new OutputChangeStep(3, 1, 2, "Get"))
        {
            Observation = "sform get <rst>",
            PreviousObservation = "sform get rst.a",
            Removed = ["sform get rst.a"],
            Added = ["sform get <rst>"],
        };
        var report = Report(Entry("A&BTests.Run", "two-words", "SCH-TYP-06", [added, renamed], layout: "phone", note: OutputDiffReport.UnknownAncestryNote));

        var text = OutputDiffMarkdown.Render(report);

        text.ShouldContain("\n\n<details><summary><code>A&amp;BTests.Run</code> (two-words) · case SCH-TYP-06 · phone · 2 changes</summary>\n");
        text.ShouldContain("Compared with `case-489-20261214-1a2b3c4-annotation`; the base is not known to be on this branch's history.\n");
        text.ShouldContain("**`Open <org>`** · `url` · added\n");
        text.ShouldContain("**`Step 1 #2`** · `sform get rst.a` → `sform get <rst>` · renamed, with the same output\n\n</details>");
        text.ShouldContain("+ url: /orgs/<org>\n");
    }

    // The steps that have a change again are with it, three and more in a row as a range.
    [Fact]
    public void Render_TellsTheStepsThatHaveAChangeAgain_AndThoseThatNearlyHaveIt()
    {
        var change = Lines(1, "page", [], ["- link \"Import\""]) with { AlsoIn = [.. Enumerable.Range(3, 5).Select(Step)], NearlyIn = [Step(9), Step(10)] };
        var others = Lines(2, "page", ["a"], []) with { AlsoIn = [Step(4)], NearlyIn = [Step(5), Step(7), Step(8), Step(9), new OutputChangeStep(12, 3, 2, "Read"), new OutputChangeStep(13, null, 1, "Open <org>")] };

        var text = Render(change, others);

        text.ShouldContain("**Step 1**, also in steps 3 to 7, nearly so in steps 9 and 10 · `page` · `$.value`\n");
        text.ShouldContain("**Step 2**, also in step 4, nearly so in steps 5 and 7 to 9, `Step 3 #2` and `Open <org>` · `page` · `$.value`\n");
    }

    [Fact]
    public void Render_TellsAnotherPage_ByItsAddresses_WithoutADiffBlock()
    {
        var change = new OutputChange(OutputChangeKind.AnotherPage, Step(4)) { Observation = "url", Removed = ["/keys"], Added = ["/keys/<rst>?tab=2"], AlsoIn = [Step(5)] };

        var text = Render(change);

        text.ShouldContain("\n\n**Step 4**, also in step 5 · Another page: `/keys` → `/keys/<rst>?tab=2`\n\n</details>");
        text.ShouldNotContain("```");
    }

    [Fact]
    public void Render_TellsWhatHappenedToAStep_WithTheNamesOfItsObservations()
    {
        var step = new OutputChangeStep(2, 2, 1, "Open <org>");
        var untitled = new OutputChangeStep(3, null, 1, "Look around");

        var text = Render(
            new OutputChange(OutputChangeKind.StepAdded, step) { Added = ["page", "url"] },
            new OutputChange(OutputChangeKind.StepRemoved, untitled) { Removed = ["value"] },
            new OutputChange(OutputChangeKind.StepMoved, step) { PreviousStep = Step(5) },
            new OutputChange(OutputChangeKind.StepReplaced, step) { PreviousStep = new OutputChangeStep(2, 2, 1, "Click \"New\""), Removed = ["page"], Added = ["url"] });

        text.ShouldContain("**Step 2** · step added: `Open <org>`\n\n```diff\n+ page\n+ url\n```\n");
        text.ShouldContain("**Look around** · step removed\n\n```diff\n- value\n```\n");
        text.ShouldContain("**Step 2** · step moved, it was Step 5: `Open <org>`\n\n**Step 2**");
        text.ShouldContain("**Step 2** · step replaced: `Click \"New\"` → `Open <org>`\n\n```diff\n- page\n+ url\n```\n");
    }

    [Fact]
    public void Render_TellsWhatAnObservationBecame_ItsEarlierName_AndOtherGeneratedNames()
    {
        var text = Render(
            Lines(1, "page", ["kind: value"], ["kind: aria"]) with { Kind = OutputChangeKind.AnotherKind, Path = null },
            Lines(2, "gone", ["kind: value"], []) with { Kind = OutputChangeKind.Removed, Path = null },
            Lines(3, "sform get <rst>", ["a"], ["b"]) with { PreviousObservation = "sform get rst.a" },
            Lines(4, "keys", ["at-1-rst-57bb-amet"], ["at-2-rst-0400-amet"]) with { Why = OutputChangeReason.Name },
            Lines(5, "GET rst.<rst-2>", ["GET rst.<rst-1>"], ["GET rst.<rst-2>"]) with { Kind = OutputChangeKind.Renamed, Path = null, PreviousObservation = "GET rst.<rst-1>", Why = OutputChangeReason.Name });

        text.ShouldContain("**Step 1** · `page` · another kind\n");
        text.ShouldContain("**Step 2** · `gone` · removed\n");
        text.ShouldContain("**Step 3** · `sform get rst.a` → `sform get <rst>` · `$.value`\n");
        text.ShouldContain("**Step 4** · `keys` · `$.value` · other generated names\n");
        text.ShouldContain("**Step 5** · `GET rst.<rst-1>` → `GET rst.<rst-2>` · other generated names\n");
    }

    // What does not count is a line at the end of a test that has something else, and nothing of one that has not.
    [Fact]
    public void Render_CountsTheDifferencesThatDoNotCount_InOneLine_OnlyOfAChangedTest()
    {
        OutputChange[] uncounted =
        [
            Lines(1, "page", ["- status: \"Saved\""], []) with { Toast = true, Counts = false },
            Lines(2, "page", [], ["- status: \"Gone\""]) with { Toast = true, Counts = false },
            Lines(2, "keys", ["b"], ["a"]) with { Why = OutputChangeReason.Order, Counts = false },
            new OutputChange(OutputChangeKind.StepNotReached, Step(3)) { Counts = false },
        ];

        var changed = Render([Lines(1, "v", ["a"], ["b"]), .. uncounted]);
        var steps = Render(Lines(1, "v", ["a"], ["b"]), uncounted[3], uncounted[3]);
        var same = OutputDiffMarkdown.Render(Report(Entry("SameTests.Run", null, "1", uncounted) with { Status = OutputDiffStatus.Same }));

        changed.ShouldContain(" · 1 change</summary>");
        changed.ShouldContain("\n+ b\n```\n\nNot counted: 2 in toasts, 1 only in another order, 1 step that was not reached.\n\n</details>");
        changed.ShouldNotContain("Saved");
        steps.ShouldContain("Not counted: 2 steps that were not reached.\n");
        same.ShouldBe("1 output compared: 1 same. No test's output changed.\n");
    }

    [Fact]
    public void Render_SaysThatTheLinesBehindTheCutAreNotCompared()
    {
        var changed = Entry("CutTests.Run", null, "1", [Lines(1, "page", ["- a"], ["- b"]) with { Cut = true }, Lines(2, "v", ["a"], ["b"])]);
        var report = Report(changed with { Diff = changed.Diff! with { Cuts = [new OutputCut(Step(1), "page"), new OutputCut(Step(2), "page"), new OutputCut(Step(3), "page"), new OutputCut(Step(3), "keys")] } });

        var text = OutputDiffMarkdown.Render(report);

        text.ShouldContain("**Step 1** · `page` · `$.value` · lines behind the cut are not compared\n");
        text.ShouldContain("**Step 2** · `v` · `$.value`\n");
        text.ShouldContain("\n\nCut by the recording, lines behind the cut are not compared: `page` in steps 2 and 3 and `keys` in step 3.\n\n</details>");
    }

    [Fact]
    public void Render_MakesFencesAndCodeSpans_LongerThanTheBackticksInside()
    {
        var change = Lines(3, "say `hi`", ["a ```` b"], []) with { Path = "$.stdout", LinesBefore = ["```"] };

        var text = OutputDiffMarkdown.Render(Report(Entry("ShellTests.Say", null, "7", [change])));

        text.ShouldContain("**Step 3** · `` say `hi` `` · `$.stdout`\n");
        text.ShouldContain("\n`````diff\n  ```\n- a ```` b\n`````\n");
        OutputDiffMarkdown.Code("`x").ShouldBe("`` `x ``");
        OutputDiffMarkdown.Code(string.Empty).ShouldBe("` `");
    }

    [Fact]
    public void Render_ShowsFortyLinesOfAChange_AndTwentyChangesOfATest()
    {
        var longOne = Lines(1, "lines", [], [.. Enumerable.Range(1, 45).Select(number => $"line {number}")]);
        var many = Enumerable.Range(1, 22).Select(number => Lines(number, "v", ["a"], ["b"])).ToList();

        var lines = OutputDiffMarkdown.Render(Report(Entry("LongTests.Lines", null, "1", [longOne])));
        var changes = OutputDiffMarkdown.Render(Report(Entry("ManyTests.Changes", null, "2", many)));

        lines.ShouldContain("+ line 40\n```\n\n… and 5 more lines.\n");
        lines.ShouldNotContain("line 41");
        changes.ShouldContain("**Step 20** · `v` · `$.value`");
        changes.ShouldNotContain("**Step 21**");
        changes.ShouldContain("… and 2 more changes.\n");
        changes.ShouldStartWith("1 output compared: 1 changed.\n\n<details><summary><code>ManyTests.Changes</code> · case 2 · 22 changes</summary>");
    }

    [Fact]
    public void Render_BoundsTheWholeText_WithOneLinePerTestThatNoLongerFits_ThenTheirNumber()
    {
        var change = Lines(1, "v", [new string('a', 300)], [new string('b', 300)]);
        var tests = Enumerable.Range(1, 30).Select(number => Entry($"T{number:00}Tests.Run", null, $"{number}", [change])).ToArray();
        var block = OutputDiffMarkdown.Render(Report(tests[0])).Length - "1 output compared: 1 changed.\n\n".Length;

        // Room for the counts, two blocks, one line of 39 characters and the last line.
        var limit = "30 outputs compared: 30 changed.\n\n".Length + (2 * block) + 64 + 50;

        var text = OutputDiffMarkdown.Render(Report(tests), limit);

        text.Length.ShouldBeLessThanOrEqualTo(limit);
        text.Split("<details>").Length.ShouldBe(3);
        text.ShouldContain("\n- `T03Tests.Run` · case `3` · 1 change\n");
        text.ShouldEndWith("\n… and 27 more tests changed.\n");
        text.ShouldNotContain("T04Tests");

        var whole = OutputDiffMarkdown.Render(Report([.. Enumerable.Range(1, 200).Select(number => Entry($"T{number:000}Tests.Run", null, $"{number}", [change]))]));
        whole.Length.ShouldBeLessThanOrEqualTo(OutputDiffMarkdown.MaxCharacters);
        whole.ShouldContain(" more tests changed.\n");
    }

    // The order of the names does not decide which changes can be read.
    [Fact]
    public void Render_KeepsTheTestsThatFit_NextToOneThatDoesNot()
    {
        var small = Lines(1, "v", ["a"], ["b"]);
        var large = Lines(1, "v", [new string('a', 2000)], [new string('b', 2000)]);

        var text = OutputDiffMarkdown.Render(Report(Entry("ATests.Run", null, "1", [large]), Entry("BTests.Run", null, "2", [small]), Entry("CTests.Run", null, "3", [small])), 1000);

        text.Length.ShouldBeLessThanOrEqualTo(1000);
        text.ShouldContain("<code>BTests.Run</code> · case 2 · 1 change</summary>");
        text.ShouldContain("<code>CTests.Run</code> · case 3 · 1 change</summary>");
        text.ShouldEndWith("</details>\n\n- `ATests.Run` · case `1` · 1 change\n");
    }

    // Compared, new and not compared are apart, and only a run whose every output is the same says that none changed: the
    // first run of a suite, or one whose key does not work, compared nothing.
    [Theory]
    [InlineData(10, 2, 3, 1, "12 outputs compared: 10 same, 2 changed. 3 new (no base), 1 not compared.")]
    [InlineData(2, 0, 0, 0, "2 outputs compared: 2 same. No test's output changed.")]
    [InlineData(1, 0, 0, 0, "1 output compared: 1 same. No test's output changed.")]
    [InlineData(0, 1, 0, 0, "1 output compared: 1 changed.")]
    [InlineData(5, 0, 1, 0, "5 outputs compared: 5 same. 1 new (no base).")]
    [InlineData(5, 0, 0, 1, "5 outputs compared: 5 same. 1 not compared.")]
    [InlineData(0, 0, 4, 0, "0 outputs compared. 4 new (no base).")]
    [InlineData(0, 0, 0, 1, "0 outputs compared. 1 not compared.")]
    [InlineData(0, 0, 0, 0, "There was no output to compare.")]
    public void Render_BeginsWithTheCounts(int same, int changed, int added, int unread, string expected)
    {
        var change = Lines(1, "v", ["a"], ["b"]);
        var report = Report(
        [
            .. Enumerable.Range(1, same).Select(number => Same($"Same{number}Tests.Run")),
            .. Enumerable.Range(1, changed).Select(number => Entry($"Changed{number}Tests.Run", null, "1", [change])),
            .. Enumerable.Range(1, added).Select(number => new OutputDiffEntry($"New{number}Tests.Run", null, "2", null, OutputDiffStatus.New, null, null, null)),
            .. Enumerable.Range(1, unread).Select(number => Unread($"Unread{number}Tests.Run", "Testiny is down.")),
        ]);

        var text = OutputDiffMarkdown.Render(report);

        text.Split('\n')[0].ShouldBe(expected);
        text.Contains(OutputDiffMarkdown.NoChange, StringComparison.Ordinal).ShouldBe(expected.EndsWith(OutputDiffMarkdown.NoChange, StringComparison.Ordinal));
        text.ShouldNotContain("New1Tests");
    }

    // The outputs of tests that did not pass are not compared, so the text does not say that none changed.
    [Fact]
    public void Render_CountsTheOutputsLeftOut()
    {
        OutputDiffMarkdown.Render(Report(Same("SameTests.Run")) with { LeftOut = 9 }).ShouldBe("1 output compared: 1 same. 9 left out (test did not pass).\n");
        OutputDiffMarkdown.Render(Report() with { LeftOut = 2 }).ShouldBe("0 outputs compared. 2 left out (test did not pass).\n");
    }

    [Fact]
    public void Render_ListsANewOutput_WhoseCaseHasRecordings()
    {
        var report = Report(
            Same("SameTests.Run"),
            new OutputDiffEntry("FirstTests.Run", null, "2", null, OutputDiffStatus.New, null, null, null),
            new OutputDiffEntry("RebasedTests.Run", null, "3", null, OutputDiffStatus.New, null, OutputDiffReport.NoBaseNote, null));

        OutputDiffMarkdown.Render(report).ShouldBe($"""
            1 output compared: 1 same. 2 new (no base).

            New, with a note:

            - `RebasedTests.Run` · case `3`: {OutputDiffReport.NoBaseNote}

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Render_IsOneLine_WhenEveryOutputIsTheSame()
    {
        OutputDiffMarkdown.Render(Report(Same("SameTests.Run"))).ShouldBe("1 output compared: 1 same. No test's output changed.\n");
    }

    [Fact]
    public void Render_ListsEachOutputThatWasNotCompared_WithItsReason()
    {
        var report = Report(
            Same("SameTests.Run"),
            new OutputDiffEntry("SchemaTests.Restore", "two-words", "SCH-01", "phone", OutputDiffStatus.Unread, null, "Testiny is down.", null),
            new OutputDiffEntry("Tests.A/Broken", null, null, null, OutputDiffStatus.Unread, null, "<b>`503`</b>\r\n@name\tsays | no", null));

        OutputDiffMarkdown.Render(report).ShouldBe("""
            1 output compared: 1 same. 2 not compared.

            Not compared:

            - `SchemaTests.Restore` (`two-words`) · case `SCH-01` · `phone`: Testiny is down.
            - `Tests.A/Broken`: ``<b>`503`</b> @name says | no``

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Render_ListsTheBasesWithANote_AlsoOfAnOutputThatIsTheSame()
    {
        const string passedOver = "the newer set case-1-20261220-ddddddd was passed over: its commit is not known to be on this branch's history";
        var change = Lines(1, "v", ["a"], ["b"]);
        var same = Same("SameTests.Run") with { Note = passedOver };

        var one = OutputDiffMarkdown.Render(Report(same, Same("PlainTests.Run")));
        var two = OutputDiffMarkdown.Render(Report(same, Entry("ChangedTests.Run", null, "2", [change], note: OutputDiffReport.UnknownAncestryNote)));

        one.ShouldBe($"""
            2 outputs compared: 2 same. No test's output changed.

            1 compared output has a note:

            - `SameTests.Run` · case `1` · same as `case-489-20261214-1a2b3c4-annotation`: {passedOver}

            """.ReplaceLineEndings("\n"));
        two.ShouldStartWith($"""
            2 outputs compared: 1 same, 1 changed.

            2 compared outputs have a note:

            - `SameTests.Run` · case `1` · same as `case-489-20261214-1a2b3c4-annotation`: {passedOver}
            - `ChangedTests.Run` · case `2` · 1 change against `case-489-20261214-1a2b3c4-annotation`: {OutputDiffReport.UnknownAncestryNote}

            <details><summary><code>ChangedTests.Run</code>
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Render_BoundsTheNotes_InTheirNumber_Length_AndShareOfTheText()
    {
        var change = Lines(1, "v", [new string('a', 300)], [new string('b', 300)]);
        var many = Enumerable.Range(1, 23).Select(number => Unread($"U{number:00}Tests.Run", "Testiny is down.")).ToArray();
        var limit = 4000;

        var list = OutputDiffMarkdown.Render(Report(many));
        var mixed = OutputDiffMarkdown.Render(Report([.. many.Select(entry => entry with { Note = new string('n', 1000) }), Entry("ChangedTests.Run", null, "2", [change])]), limit);

        list.ShouldContain("- `U20Tests.Run` · case `1`: Testiny is down.\n- … and 3 more.\n");
        list.ShouldNotContain("U21Tests");
        mixed.Length.ShouldBeLessThanOrEqualTo(limit);
        mixed.IndexOf("- … and ", StringComparison.Ordinal).ShouldBeLessThanOrEqualTo(limit / 2);
        mixed.ShouldContain("<details><summary><code>ChangedTests.Run</code>");
        OutputDiffMarkdown.Note(new string('n', 1000)).ShouldBe(new string('n', 300) + "…");
        OutputDiffMarkdown.Note(new string('n', 299) + "\U0001F600 and more").ShouldBe(new string('n', 299) + "…");
    }

    private static string Render(params OutputChange[] changes)
    {
        return OutputDiffMarkdown.Render(Report(Entry("SampleTests.Run", null, "1", changes)));
    }

    private static OutputChangeStep Step(int number)
    {
        return new OutputChangeStep(number, number, 1, "Read");
    }

    // The changed lines of the value of an observation.
    private static OutputChange Lines(int step, string observation, IReadOnlyList<string> removed, IReadOnlyList<string> added)
    {
        return new OutputChange(OutputChangeKind.Lines, Step(step)) { Observation = observation, Path = "$.value", Removed = removed, Added = added };
    }

    private static OutputDiffReport Report(params OutputDiffEntry[] tests)
    {
        return new OutputDiffReport("3a742140f0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5", tests);
    }

    private static OutputDiffEntry Same(string test)
    {
        return Entry(test, null, "1", []) with { Status = OutputDiffStatus.Same };
    }

    private static OutputDiffEntry Unread(string test, string note)
    {
        return new OutputDiffEntry(test, null, "1", null, OutputDiffStatus.Unread, null, note, null);
    }

    private static OutputDiffEntry Entry(string test, string? variant, string caseId, IReadOnlyList<OutputChange> changes, string? layout = null, string? note = null)
    {
        return new OutputDiffEntry(test, variant, caseId, layout, OutputDiffStatus.Changed, "case-489-20261214-1a2b3c4-annotation", note, new OutputDiff(changes));
    }
}
