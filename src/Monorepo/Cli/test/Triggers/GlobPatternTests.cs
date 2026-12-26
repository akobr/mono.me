using _42.Monorepo.Cli.Triggers;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers;

public class GlobPatternTests
{
    [Theory]
    [InlineData("**/*.md", "readme.md", true)]
    [InlineData("**/*.md", "docs/a/readme.md", true)]
    [InlineData("*.md", "docs/readme.md", false)]
    [InlineData("docs/**", "docs/a/b.txt", true)]
    [InlineData("docs/**", "docs", false)]
    [InlineData("docs/**", "docs2/a.txt", false)]
    [InlineData("docs/**/a.txt", "docs/a.txt", true)]
    [InlineData("docs/**/a.txt", "docs/x/y/a.txt", true)]
    [InlineData("docs/**/a.txt", "docs/xa.txt", false)]
    [InlineData("src/*/test", "src/a/test", true)]
    [InlineData("src/*/test", "src/a/b/test", false)]
    [InlineData("a?c", "abc", true)]
    [InlineData("a?c", "a/c", false)]
    [InlineData("**", "anything/at/all", true)]
    [InlineData("feat/**", "feat/424-179", true)]
    [InlineData("release/*", "release/1.0/x", false)]
    [InlineData("a.b", "axb", false)]
    [InlineData("README.md", "readme.md", false)]
    [InlineData("main", "main\n", false)]
    public void IsMatch_KnowsThreeWildcards(string pattern, string value, bool expected)
    {
        GlobPattern.TryParse(pattern, out var parsed, out _).ShouldBeTrue();

        parsed.IsMatch(value).ShouldBe(expected);
    }

    [Theory]
    [InlineData("*.{cs,md}")]
    [InlineData("[ab].cs")]
    [InlineData("!docs/**")]
    [InlineData(" ")]
    public void TryParse_RefusesWhatItWouldNotUnderstand(string pattern)
    {
        GlobPattern.TryParse(pattern, out _, out var error).ShouldBeFalse();

        error.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("src/A/*.*", "src/a/LICENSE", true)]
    [InlineData("src/A/**/*.*", "src/A/x/LICENSE", true)]
    [InlineData("*.*", "LICENSE", true)]
    [InlineData("src/A/*.*", "src/A/x/LICENSE", false)]
    [InlineData("src/A/x*.*", "src/A/xy", false)]
    [InlineData("src/A/*.CS", "src/A/a.cs", true)]
    public void CreateForMsBuild_FollowsItsRules(string pattern, string value, bool expected)
    {
        GlobPattern.CreateForMsBuild(pattern).IsMatch(value).ShouldBe(expected);
    }

    [Fact]
    public void Create_TakesEveryNameOfAFile()
    {
        GlobPattern.Create("src/[id]/**").IsMatch("src/[id]/page.vue").ShouldBeTrue();
    }
}
