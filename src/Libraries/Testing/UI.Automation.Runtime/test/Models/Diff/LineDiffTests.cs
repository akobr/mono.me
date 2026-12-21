using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The lines of a change as a unified diff, from the longest common subsequence, with 3 lines of context.
public sealed class LineDiffTests
{
    [Fact]
    public void Of_IsEmpty_ForTheSameLines()
    {
        LineDiff.Of(["a", "b"], ["a", "b"]).ShouldBeEmpty();
    }

    [Fact]
    public void Of_ShowsAReplacedLine_RemovedFirst_WithoutAHeader_AtTheStart()
    {
        LineDiff.Of(["Restored v1."], ["Restored version 1."]).ShouldBe(["- Restored v1.", "+ Restored version 1."]);
        LineDiff.Of([], ["added"]).ShouldBe(["+ added"]);
        LineDiff.Of(["a", "b"], ["a"]).ShouldBe(["  a", "- b"]);
    }

    [Fact]
    public void Of_KeepsThreeLinesOfContext_WithTheHeaderOfAHunkInside()
    {
        var before = Enumerable.Range(1, 12).Select(number => $"line {number}").ToList();
        var after = before.ToList();
        after[6] = "line seven";

        LineDiff.Of(before, after).ShouldBe(["@@ -4,7 +4,7 @@", "  line 4", "  line 5", "  line 6", "- line 7", "+ line seven", "  line 8", "  line 9", "  line 10"]);
    }

    [Fact]
    public void Of_SplitsChangesFarApart_IntoHunks_AndJoinsCloseOnes()
    {
        var before = Enumerable.Range(1, 20).Select(number => $"{number}").ToList();
        var apart = before.ToList();
        apart[1] = "two";
        apart[17] = "eighteen";
        var close = before.ToList();
        close[1] = "two";
        close[8] = "nine";

        var hunks = LineDiff.Of(before, apart);
        var joined = LineDiff.Of(before, close);

        hunks.Where(line => line.StartsWith("@@", StringComparison.Ordinal)).ShouldBe(["@@ -1,5 +1,5 @@", "@@ -15,6 +15,6 @@"]);

        // One hunk from the first line of both: no header.
        joined.ShouldNotContain(line => line.StartsWith("@@", StringComparison.Ordinal));
        joined.Count.ShouldBe(14);
    }

    [Fact]
    public void Of_ShowsAnInsertedLine_WithoutMovingTheOthers()
    {
        LineDiff.Of(["a", "b", "c"], ["a", "x", "b", "c"]).ShouldBe(["  a", "+ x", "  b", "  c"]);
        LineDiff.Of(["a", "b", "c", "d", "e"], ["a", "c", "e"]).ShouldBe(["  a", "- b", "  c", "- d", "  e"]);
    }
}
