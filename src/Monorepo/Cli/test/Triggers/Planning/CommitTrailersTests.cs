using _42.Monorepo.Cli.Triggers.Planning;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Planning;

public class CommitTrailersTests
{
    [Theory]
    [InlineData("ci: build\n\nMrepo-Trigger: verify src/A", "verify src/A")]
    [InlineData("ci: build\n\nMrepo-Trigger: verify src/A\nMrepo-Trigger: verify src/B\n", "verify src/A|verify src/B")]
    [InlineData("ci: build\r\n\r\nMrepo-Trigger: verify src/A\r\n", "verify src/A")]
    [InlineData("ci: build\n\nText.\n\nmrepo-trigger:verify src/A\nSigned-off-by: A <a@b.c>", "verify src/A")]
    [InlineData("ci: build\n\nMrepo-Trigger: verify src/A\n\nCo-Authored-By: A <a@b.c>", "verify src/A")]
    [InlineData("ci: build\n\nMrepo-Trigger: verify src/A\n  \n\nCo-Authored-By: A <a@b.c>\n  continued", "verify src/A")]
    public void Parse_ReadsAllTrailersAtTheEnd(string message, string expected)
    {
        var trailers = CommitTrailers.Parse(message);

        trailers.Requests.ShouldBe(expected.Split('|'));
        trailers.MisplacedLines.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Mrepo-Trigger: verify src/A")]
    [InlineData("ci: build\nMrepo-Trigger: verify src/A")]
    [InlineData("ci: build\n\nWrite this:\nMrepo-Trigger: verify src/A")]
    [InlineData("ci: build\n\nMrepo-Trigger: verify src/A\n\nMore text.")]
    public void Parse_ReportsALineInAnotherPlace(string message)
    {
        var trailers = CommitTrailers.Parse(message);

        trailers.Requests.ShouldBeEmpty();
        trailers.MisplacedLines.ShouldBe(["verify src/A"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ci: build")]
    [InlineData("ci: build\n\n    Mrepo-Trigger: verify src/A")]
    [InlineData("ci: build\n\nMrepo-Triggers: verify src/A")]
    public void Parse_FindsNothingElse(string message)
    {
        var trailers = CommitTrailers.Parse(message);

        trailers.Requests.ShouldBeEmpty();
        trailers.MisplacedLines.ShouldBeEmpty();
    }
}
