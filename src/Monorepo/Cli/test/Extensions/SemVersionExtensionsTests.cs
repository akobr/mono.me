using _42.Monorepo.Cli.Commands.Release;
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

    [Theory]

    // Without a stable release
    [InlineData(null, "2.0.0-beta.1", ReleaseChange.None, "2.0.0")]
    [InlineData(null, "0.1.0-alpha", ReleaseChange.Major, "0.1.0")]
    [InlineData(null, "1.0.0-beta.1+build.5", ReleaseChange.Minor, "1.0.0")]

    // The final version is high enough
    [InlineData("1.0.3", "2.0.0-beta.1", ReleaseChange.None, "2.0.0")]
    [InlineData("1.0.3", "2.0.0-beta.1", ReleaseChange.Patch, "2.0.0")]
    [InlineData("1.0.3", "2.0.0-beta.1", ReleaseChange.Minor, "2.0.0")]
    [InlineData("1.0.3", "2.0.0-beta.1", ReleaseChange.Major, "2.0.0")]
    [InlineData("1.0.3", "1.1.0-beta.1", ReleaseChange.Patch, "1.1.0")]
    [InlineData("1.0.3", "1.1.0-beta.1", ReleaseChange.Minor, "1.1.0")]
    [InlineData("1.0.3", "1.0.4-beta.1", ReleaseChange.None, "1.0.4")]
    [InlineData("1.0.3", "1.0.4-beta.1", ReleaseChange.Patch, "1.0.4")]
    [InlineData("1.0.3", "1.0.7-beta.1", ReleaseChange.Patch, "1.0.7")]

    // The changes need a higher version
    [InlineData("1.0.3", "1.0.4-beta.1", ReleaseChange.Minor, "1.1.0")]
    [InlineData("1.0.3", "1.1.0-beta.1", ReleaseChange.Major, "2.0.0")]
    [InlineData("1.0.3", "1.0.4-beta.1", ReleaseChange.Major, "2.0.0")]

    // Before 1.0.0, a new minor version is enough for a breaking change
    [InlineData("0.9.0", "0.10.0-beta.1", ReleaseChange.Major, "0.10.0")]
    [InlineData("0.9.0", "1.0.0-beta.1", ReleaseChange.Major, "1.0.0")]
    [InlineData("0.9.0", "0.9.1-beta.1", ReleaseChange.Major, "1.0.0")]
    [InlineData("0.9.0", "0.9.1-beta.1", ReleaseChange.Minor, "0.10.0")]
    public void TheNextStable_IsTheFinalVersion_WhenItIsHighEnough(string? lastStable, string prerelease, ReleaseChange change, string expected)
    {
        var lastStableVersion = lastStable is null ? null : SemVersion.Parse(lastStable);

        SemVersion.Parse(prerelease).GetNextStable(lastStableVersion, change).ToString().ShouldBe(expected);
    }
}
