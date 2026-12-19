namespace _42.Testing.UI.Automation.Abstractions.UnitTests;

public sealed class RecordingStorePathsTests
{
    [Theory]
    [InlineData("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm", true)]
    [InlineData("runs/20261219-101500-3a6b6db/summary.md", true)]
    [InlineData("summary.md", true)]
    [InlineData("", false)]
    [InlineData("/rooted", false)]
    [InlineData("trailing/", false)]
    [InlineData("a//b", false)]
    [InlineData("a/../b", false)]
    [InlineData("./a", false)]
    [InlineData(@"a\b", false)]
    [InlineData("C:/a", false)]
    [InlineData("a/b?c", false)]
    [InlineData("a/\tb", false)]
    public void IsPath_TakesNamesSeparatedBySlashes(string path, bool expected)
    {
        RecordingStorePaths.IsPath(path).ShouldBe(expected);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("SCH-TYP-06/", true)]
    [InlineData("SCH-TYP-06/case-", true)]
    [InlineData("/", false)]
    [InlineData("../", false)]
    [InlineData("a//", false)]
    public void IsPrefix_AlsoTakesAnEmptyOrPartialLastName(string prefix, bool expected)
    {
        RecordingStorePaths.IsPrefix(prefix).ShouldBe(expected);
    }

    [Fact]
    public void CombineAndNameOf_JoinAndSplitTheNames()
    {
        RecordingStorePaths.Combine("SCH-TYP-06", "case.webm").ShouldBe("SCH-TYP-06/case.webm");
        RecordingStorePaths.Combine("SCH-TYP-06/", "case.webm").ShouldBe("SCH-TYP-06/case.webm");
        RecordingStorePaths.Combine(string.Empty, "case.webm").ShouldBe("case.webm");
        RecordingStorePaths.NameOf("SCH-TYP-06/case.webm").ShouldBe("case.webm");
        RecordingStorePaths.NameOf("case.webm").ShouldBe("case.webm");
        Should.Throw<ArgumentException>(() => RecordingStorePaths.CheckPath("../x", "path")).ParamName.ShouldBe("path");
    }
}
