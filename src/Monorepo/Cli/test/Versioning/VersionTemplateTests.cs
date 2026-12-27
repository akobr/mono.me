using _42.Monorepo.Cli.Commands.Release;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Versioning;
using Semver;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Versioning;

public class VersionTemplateTests
{
    [Fact]
    public void TheDefaultValuesOfTheTool_AreVersions()
    {
        new VersionTemplate(Constants.DEFAULT_INITIAL_VERSION).Version.ToString().ShouldBe("0.1.0-alpha");
        new ReleasePreview().VersionDefinition.Version.ToString().ShouldBe("1.0.0");
    }

    [Theory]
    [InlineData("1.0", false)]
    [InlineData("1.0-beta.1.2", false)]
    [InlineData("1.0+build.1.2", false)]
    [InlineData("1.0.0", true)]
    [InlineData("1.0.0-beta.1", true)]
    public void HasPatch_CountsOnlyTheNumbers(string template, bool expected)
    {
        new VersionTemplate(template).HasPatch.ShouldBe(expected);
    }

    [Theory]
    [InlineData("1.0", "1.0.0", "1.0", "1.0.1")]
    [InlineData("0.1-alpha", "0.1.0-alpha", "0.1-alpha", "0.1.1-alpha")]
    [InlineData("1.0-beta.1", "1.0.0-beta.1", "1.0-beta.1", "1.0.1-beta.1")]
    [InlineData("1.0.0", "1.0.0", "1.0.1", "1.0.1")]
    [InlineData("0.1.0-alpha", "0.1.0-alpha", "0.1.1-alpha", "0.1.1-alpha")]
    [InlineData("1.0.0-beta.1", "1.0.0-beta.1", "1.0.1-beta.1", "1.0.1-beta.1")]
    [InlineData("1.0.3", "1.0.3", "1.0.4", "1.0.4")]
    public void TheNextPatch_IsWrittenAsTheVersionFile(string versionFile, string previous, string expectedTemplate, string expectedVersion)
    {
        var next = VersionTemplate.CreateLike(new VersionTemplate(versionFile), SemVersion.Parse(previous).GetNextPatch());

        next.Template.ShouldBe(expectedTemplate);
        next.Version.ToString().ShouldBe(expectedVersion);
    }

    [Fact]
    public void WithoutAVersionFile_GitCountsThePatch()
    {
        VersionTemplate.CreateLike(null, new SemVersion(1, 0, 4)).Template.ShouldBe("1.0");
    }
}
