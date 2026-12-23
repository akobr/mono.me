using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The Markdown of an output diff: the counts, the notes, names in code, fences longer than their content's backticks, and
// each limit.
public sealed class OutputDiffMarkdownTests
{
    [Fact]
    public void Render_ShowsAChangedTest_WithItsNamesInCode()
    {
        var change = new OutputChange(
            OutputChangeKind.Changed,
            "Step 2",
            "sform story schema annotation restore <rst> --version 1 -f",
            null,
            "$.stdout",
            ["Restored v1 of the schema for '<rst>' as v3."],
            ["Restored version 1 of the schema for '<rst>' as v3."]);
        var report = Report(Entry("SchemaRestoreTests.Schema_Restore", "annotation", "489", [change]));

        var text = OutputDiffMarkdown.Render(report);

        text.ShouldBe("""
            1 output compared: 1 changed.

            <details><summary><code>SchemaRestoreTests.Schema_Restore</code> (annotation) · case 489 · 1 change</summary>

            Compared with `case-489-20261214-1a2b3c4-annotation`.

            **Step 2** · `sform story schema annotation restore <rst> --version 1 -f` · `$.stdout`

            ```diff
            - Restored v1 of the schema for '<rst>' as v3.
            + Restored version 1 of the schema for '<rst>' as v3.
            ```

            </details>


            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Render_HtmlEncodesTheSummary_AndPutsATitleWithAPlaceholderInCode()
    {
        var added = new OutputChange(OutputChangeKind.Added, "Open <org>", "url", null, null, [], ["kind: url", "url: /orgs/<org>"]);
        var renamed = new OutputChange(OutputChangeKind.Changed, "Step 1 #2", "sform get <rst>", "sform get rst.a", null, ["sform get rst.a"], ["sform get <rst>"]);
        var report = Report(Entry("A&BTests.Run", "two-words", "SCH-TYP-06", [added, renamed], layout: "phone", note: OutputDiffReport.UnknownAncestryNote));

        var text = OutputDiffMarkdown.Render(report);

        text.ShouldContain("\n\n<details><summary><code>A&amp;BTests.Run</code> (two-words) · case SCH-TYP-06 · phone · 2 changes</summary>\n");
        text.ShouldContain("Compared with `case-489-20261214-1a2b3c4-annotation`; the base is not known to be on this branch's history.\n");
        text.ShouldContain("**`Open <org>`** · `url` · added\n");
        text.ShouldContain("**Step 1 #2** · `sform get rst.a` → `sform get <rst>`\n");
        text.ShouldContain("+ url: /orgs/<org>\n");
    }

    [Fact]
    public void Render_MakesFencesAndCodeSpans_LongerThanTheBackticksInside()
    {
        var change = new OutputChange(OutputChangeKind.Changed, "Step 3", "say `hi`", null, "$.stdout", ["```", "a ```` b"], ["```"]);

        var text = OutputDiffMarkdown.Render(Report(Entry("ShellTests.Say", null, "7", [change])));

        text.ShouldContain("**Step 3** · `` say `hi` `` · `$.stdout`\n");
        text.ShouldContain("\n`````diff\n  ```\n- a ```` b\n`````\n");
        OutputDiffMarkdown.Code("`x").ShouldBe("`` `x ``");
        OutputDiffMarkdown.Code(string.Empty).ShouldBe("` `");
    }

    [Fact]
    public void Render_ShowsFortyLinesOfAChange_AndTwentyChangesOfATest()
    {
        var longOne = new OutputChange(OutputChangeKind.Changed, "Step 1", "lines", null, "$.value", [], [.. Enumerable.Range(1, 45).Select(number => $"line {number}")]);
        var many = Enumerable.Range(1, 22).Select(number => new OutputChange(OutputChangeKind.Changed, $"Step {number}", "v", null, "$.value", ["a"], ["b"])).ToList();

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
        var change = new OutputChange(OutputChangeKind.Changed, "Step 1", "v", null, "$.value", [new string('a', 300)], [new string('b', 300)]);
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
        var change = new OutputChange(OutputChangeKind.Changed, "Step 1", "v", null, "$.value", ["a"], ["b"]);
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
        var change = new OutputChange(OutputChangeKind.Changed, "Step 1", "v", null, "$.value", ["a"], ["b"]);
        var same = Same("SameTests.Run") with { Note = passedOver };

        var one = OutputDiffMarkdown.Render(Report(same, Same("PlainTests.Run")));
        var two = OutputDiffMarkdown.Render(Report(same, Entry("ChangedTests.Run", null, "2", [change], note: OutputDiffReport.UnknownAncestryNote)));

        one.ShouldBe($"""
            2 outputs compared: 2 same. No test's output changed.

            1 base has a note:

            - `SameTests.Run` · case `1` · same as `case-489-20261214-1a2b3c4-annotation`: {passedOver}

            """.ReplaceLineEndings("\n"));
        two.ShouldStartWith($"""
            2 outputs compared: 1 same, 1 changed.

            2 bases have a note:

            - `SameTests.Run` · case `1` · same as `case-489-20261214-1a2b3c4-annotation`: {passedOver}
            - `ChangedTests.Run` · case `2` · 1 change against `case-489-20261214-1a2b3c4-annotation`: {OutputDiffReport.UnknownAncestryNote}

            <details><summary><code>ChangedTests.Run</code>
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Render_BoundsTheNotes_InTheirNumber_Length_AndShareOfTheText()
    {
        var change = new OutputChange(OutputChangeKind.Changed, "Step 1", "v", null, "$.value", [new string('a', 300)], [new string('b', 300)]);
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
