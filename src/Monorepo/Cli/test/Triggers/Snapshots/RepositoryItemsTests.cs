using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Snapshots;

public class RepositoryItemsTests
{
    [Fact]
    public void Create_FollowsTheRulesOfTheTool()
    {
        var items = Create(
            """{ "items": [{ "path": "tools/x", "type": "web" }, { "path": "src/Area/App", "type": "web" }, { "path": "tools/gone" }] }""",
            "readme.md",
            "src/readme.md",
            "src/Area/App/src/App.csproj",
            "src/Area/App/test/App.UnitTests.csproj",
            "src/Area/Group/Lib/Lib.csproj",
            "src/Area/Group/web/src/package.json",
            "src/Area/Group/notes/a.txt",
            "src/Area/.hidden/Hidden.csproj",
            "src/Area/bin/Output.csproj",
            "src/Single/Single.csproj",
            "tools/x/run.ps1");

        items.All.Select(item => (item.Path, item.Kind, item.TypeKey)).ShouldBe(
        [
            (".", RecordType.Repository, null),
            ("src/Area", RecordType.TopWorkstead, null),
            ("src/Area/App", RecordType.Project, "web"),
            ("src/Area/Group", RecordType.Workstead, "dotnet-workstead"),
            ("src/Area/Group/Lib", RecordType.Project, "dotnet-project"),
            ("src/Area/Group/notes", RecordType.Workstead, "dotnet-workstead"),
            ("src/Area/Group/web", RecordType.Project, "dotnet-project"),
            ("src/Single", RecordType.TopWorkstead, null),
            ("tools/x", RecordType.Special, "web"),
        ]);
    }

    [Theory]
    [InlineData("readme.md", ".")]
    [InlineData("src/readme.md", ".")]
    [InlineData("src/Area/readme.md", "src/Area")]
    [InlineData("src/Area/App/src/deep/File.cs", "src/Area/App")]
    [InlineData("src/Area/Apple/File.cs", "src/Area")]
    [InlineData("src/Gone/File.cs", ".")]
    public void GetOwner_IsTheDeepestItem(string file, string expected)
    {
        Create("{}", "src/Area/App/src/App.csproj").GetOwner(file).Path.ShouldBe(expected);
    }

    [Theory]
    [InlineData("src/A//x")]
    [InlineData("src/A//b/App.csproj")]
    [InlineData("src//A/x")]
    [InlineData("src//App.csproj")]
    public void Create_LeavesOutAFolderWithoutAName(string file)
    {
        // The name of the file or of a folder began with a backslash.
        var items = Create("{}", "src/A/App/App.csproj", file);

        items.All.Select(item => item.Path).ShouldBe([".", "src/A", "src/A/App"]);
        items.GetOwner(file).Path.ShouldBe(file.StartsWith("src/A", StringComparison.Ordinal) ? "src/A" : ".");
    }

    [Fact]
    public void Create_KnowsTheSourceFolderWhenItIsConfigured()
    {
        var items = Create(
            """{ "items": [{ "path": "src" }, { "path": "src/Area/App/src" }] }""",
            "src/readme.md",
            "src/Area/App/src/App.csproj");

        items.All.Select(item => (item.Path, item.Kind)).ShouldBe(
        [
            (".", RecordType.Repository),
            ("src", RecordType.Special),
            ("src/Area", RecordType.TopWorkstead),
            ("src/Area/App", RecordType.Project),
        ]);

        items.GetOwner("src/readme.md").Path.ShouldBe("src");
        items.GetSelfAndAncestors("src/Area").Select(item => item.Path).ShouldBe(["src/Area", "src", "."]);
    }

    [Theory]
    [InlineData("src/A/A.csproj", true)]
    [InlineData("src/A/A.fsproj", true)]
    [InlineData("src/A/Directory.Build.proj", false)]
    [InlineData("src/A.csproj/readme", false)]
    [InlineData("src/A/csproj", false)]
    public void IsProjectFile_KnowsTheExtensions(string file, bool expected)
    {
        RepositoryItems.IsProjectFile(file).ShouldBe(expected);
    }

    private static RepositoryItems Create(string configuration, params string[] files)
    {
        return RepositoryItems.Create(new MemorySnapshot(files), TriggersConfigurationReader.Read(configuration));
    }
}
