using _42.Monorepo.Cli.Extensions;
using Semver;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Extensions;

public class SemVersionExtensionsTests
{
    [Theory]
    [InlineData("1.0.0", "2.0.0", "1.1.0", "1.0.1")]
    [InlineData("1.2.3", "2.0.0", "1.3.0", "1.2.4")]
    [InlineData("0.1.0-alpha", "1.0.0", "0.2.0", "0.1.1-alpha")]
    [InlineData("1.0.0-beta.1", "2.0.0", "1.1.0", "1.0.1-beta.1")]
    [InlineData("1.0.0-beta.1+build.5", "2.0.0", "1.1.0", "1.0.1-beta.1")]
    public void OnlyTheNextPatch_StaysAPrerelease(string previous, string major, string minor, string patch)
    {
        var version = SemVersion.Parse(previous);

        version.GetNextMajor().ToString().ShouldBe(major);
        version.GetNextMinor().ToString().ShouldBe(minor);
        version.GetNextPatch().ToString().ShouldBe(patch);
    }
}
