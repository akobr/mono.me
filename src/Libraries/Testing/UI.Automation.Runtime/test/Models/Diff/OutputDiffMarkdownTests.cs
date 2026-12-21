using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The Markdown of an output diff: names in code, fences longer than their content's backticks, and each limit.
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

        text.ShouldStartWith("<details><summary><code>A&amp;BTests.Run</code> (two-words) · case SCH-TYP-06 · phone · 2 changes</summary>\n");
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
        changes.ShouldStartWith("<details><summary><code>ManyTests.Changes</code> · case 2 · 22 changes</summary>");
    }

    [Fact]
    public void Render_BoundsTheWholeText_WithOneLinePerTestThatNoLongerFits_ThenTheirNumber()
    {
        var change = new OutputChange(OutputChangeKind.Changed, "Step 1", "v", null, "$.value", [new string('a', 300)], [new string('b', 300)]);
        var tests = Enumerable.Range(1, 30).Select(number => Entry($"T{number:00}Tests.Run", null, $"{number}", [change])).ToArray();
        var block = OutputDiffMarkdown.Render(Report(tests[0])).Length;

        // Room for two blocks, one line of 39 characters and the last line.
        var limit = (2 * block) + 64 + 50;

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

    [Fact]
    public void Render_SaysSo_WithoutAChangedTest()
    {
        var report = Report(
            Entry("SameTests.Run", null, "1", []) with { Status = OutputDiffStatus.Same },
            new OutputDiffEntry("NewTests.Run", null, "2", null, OutputDiffStatus.New, null, null, null));

        OutputDiffMarkdown.Render(report).ShouldBe("No test's output changed.\n");
    }

    private static OutputDiffReport Report(params OutputDiffEntry[] tests)
    {
        return new OutputDiffReport("3a742140f0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5", tests);
    }

    private static OutputDiffEntry Entry(string test, string? variant, string caseId, IReadOnlyList<OutputChange> changes, string? layout = null, string? note = null)
    {
        return new OutputDiffEntry(test, variant, caseId, layout, OutputDiffStatus.Changed, "case-489-20261214-1a2b3c4-annotation", note, new OutputDiff(changes));
    }
}
