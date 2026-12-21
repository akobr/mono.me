using _42.Testing.UI.Automation.Runtime.Models;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models;

// The parts of a snapshot reading that need no page: the masks of the password values, the path and the error line.
public sealed class AriaSnapshotsTests
{
    [Fact]
    public void Mask_ReplacesAValue_InTheTwoFormsASnapshotWrites_TheLongestFirst()
    {
        var snapshot = "- textbox \"Password\": S3cret Pa55\r\n- textbox \"Repeat\": \"a\\\\b \\\"c\\\"\"\r\n- text: S3cret Pa55 and more";

        var masked = AriaSnapshots.Mask(snapshot, ["  S3cret\tPa55 ", "a\\b \"c\"", "S3cret"]);

        masked.ShouldBe("- textbox \"Password\": ***\r\n- textbox \"Repeat\": \"***\"\r\n- text: *** and more");
    }

    [Fact]
    public void Mask_ReplacesAShortValue_OnlyAsTheWholeTextOfATextBox()
    {
        var snapshot = "- textbox \"Pin\": abc\n- textbox \"Code\": \"abc\"\n- text: abc stays\n- textbox \"Other\": xabc";

        AriaSnapshots.Mask(snapshot, ["abc", null, " "]).ShouldBe("- textbox \"Pin\": ***\n- textbox \"Code\": ***\n- text: abc stays\n- textbox \"Other\": xabc");
    }

    [Theory]
    [InlineData("https://admin.example.test/orgs/acme%20corp?tab=keys#top", "/orgs/acme corp")]
    [InlineData("https://admin.example.test", "/")]
    [InlineData("about:blank", "blank")]
    public void PathOf_IsThePathDecoded_WithoutQueryAndFragment(string url, string expected)
    {
        AriaSnapshots.PathOf(url).ShouldBe(expected);
    }

    [Fact]
    public void ErrorOf_IsOneLineOfAtMost200Characters()
    {
        AriaSnapshots.ErrorOf(new InvalidOperationException("first\nsecond")).ShouldBe("InvalidOperationException: first second");

        var cut = AriaSnapshots.ErrorOf(new InvalidOperationException(new string('x', 300)));
        cut.Length.ShouldBe(200);
        cut.ShouldEndWith("x…");
    }
}
