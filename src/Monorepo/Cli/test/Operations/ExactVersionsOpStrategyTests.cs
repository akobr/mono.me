using System.IO.Abstractions.TestingHelpers;
using _42.Monorepo.Cli.Cache;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Model.Records;
using _42.Monorepo.Cli.Operations.Strategies;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Operations;

public class ExactVersionsOpStrategyTests
{
    [Theory]
    [InlineData("<Version>1.2-beta.1</Version>", "1.2.0-beta.1")]
    [InlineData("<Version>1.2.3</Version><PackageVersion>2.0</PackageVersion>", "2.0.0")]
    [InlineData("<VersionPrefix>1.2.0</VersionPrefix>", "1.2.0")]
    [InlineData("<VersionPrefix>1.2.0</VersionPrefix><VersionSuffix>beta</VersionSuffix>", "1.2.0-beta")]
    [InlineData("<VersionPrefix>1.2.0</VersionPrefix><VersionSuffix>beta.1</VersionSuffix>", "1.2.0-beta.1")]
    [InlineData("<VersionPrefix>1.2.0.4</VersionPrefix><VersionSuffix>beta.1</VersionSuffix>", "1.2.0-beta.1+4")]
    [InlineData("<VersionPrefix>1.2.0</VersionPrefix><VersionSuffix></VersionSuffix>", "1.2.0")]
    [InlineData("<VersionPrefix>1.2.0</VersionPrefix><VersionSuffix>$(Suffix)</VersionSuffix>", "1.2.0")]
    public async Task TheVersionOfAProjectFile_IsRead(string properties, string expected)
    {
        var fileSystem = new MockFileSystem();
        var project = fileSystem.Path.GetFullPath("/repo/src/Shop/Api");
        fileSystem.AddFile(
            fileSystem.Path.Combine(project, "src", "Api.csproj"),
            new MockFileData($"<Project><PropertyGroup>{properties}</PropertyGroup></Project>"));

        var record = Mock.Of<IRecord>(r => r.Path == project && r.Type == RecordType.Project);
        var options = Mock.Of<IItemOptionsProvider>(p => p.GetOptions(project) == new ItemOptions { Exclude = new[] { Excludes.VERSION } });

        var versions = await new ExactVersionsOpStrategy(fileSystem, options, new FileContentCache(fileSystem))
            .OperateAsync(Mock.Of<IItem>(i => i.Record == record), TestContext.Current.CancellationToken);

        versions.PackageVersion.ToString().ShouldBe(expected);
    }
}
