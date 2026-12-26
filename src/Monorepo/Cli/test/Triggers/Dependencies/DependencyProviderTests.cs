using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Dependencies;

public class DependencyProviderTests
{
    private const string APP = "src/A/App/src/App.csproj";
    private const string LIBRARY = "src/A/Lib/src/Lib.csproj";

    [Fact]
    public void MsBuild_ReadsReferencesWithBackslashesListsAndPatterns()
    {
        var graph = CreateGraph(new()
        {
            [APP] = Projects.Containing(
                """<ProjectReference Include="..\..\Lib\src\Lib.csproj;$(MSBuildThisFileDirectory)../../Two/src/Two.csproj" />""",
                """<ProjectReference Include="..\..\Plugins\**\*.csproj" />"""),
            [LIBRARY] = Projects.Referencing(),
            ["src/A/Two/src/Two.csproj"] = Projects.Referencing(),
            ["src/A/Plugins/One/One.csproj"] = Projects.Referencing(),
        });

        graph.GetUsersOfProject(LIBRARY).ShouldBe([APP]);
        graph.GetUsersOfProject("src/A/Two/src/Two.csproj").ShouldBe([APP]);
        graph.GetUsersOfProject("src/A/Plugins/One/One.csproj").ShouldBe([APP]);
        graph.Notes.ShouldBeEmpty();
    }

    [Fact]
    public void MsBuild_ReadsTheOldNamespaceOfProjectFiles()
    {
        var graph = CreateGraph(new()
        {
            [APP] = """
                <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <ItemGroup><ProjectReference Include="..\..\Lib\src\Lib.csproj" /></ItemGroup>
                </Project>
                """,
            [LIBRARY] = Projects.Referencing(),
        });

        graph.GetUsersOfProject(LIBRARY).ShouldBe([APP]);
    }

    [Fact]
    public void MsBuild_ReadsFilesFromOtherFolders()
    {
        var graph = CreateGraph(new()
        {
            [APP] = Projects.Containing(
                """<EmbeddedResource Include="..\..\Lib\data\catalog.json" LogicalName="x" />""",
                """<None Include="../../../../docs/**/*.md" />""",
                """<Compile Include="..\src\Own.cs" />""",
                """<PackageReference Include="Some.Package" />""",
                """<Using Include="System.IO" />"""),
        });

        graph.GetUsersOfFile("src/A/Lib/data/catalog.json").ShouldBe([APP]);
        graph.GetUsersOfFile("docs/a/b.md").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/App/src/Own.cs").ShouldBeEmpty();
        graph.GetUsersOfFile("System.IO").ShouldBeEmpty();
    }

    [Fact]
    public void MsBuild_ReadsImports()
    {
        var graph = CreateGraph(new()
        {
            [APP] = """<Project><Import Project="..\..\Lib\build\Lib.targets" /><Import Project="Sdk.props" Sdk="X" /></Project>""",
        });

        graph.GetUsersOfFile("src/A/Lib/build/Lib.targets").ShouldBe([APP]);
    }

    [Fact]
    public void MsBuild_SaysWhatItCannotFollow()
    {
        var graph = CreateGraph(new()
        {
            [APP] = Projects.Containing("""<ProjectReference Include="$(LibPath)\Lib.csproj" />"""),
            [LIBRARY] = "<Project",
        });

        graph.Notes.Count.ShouldBe(2);
        graph.Notes.ShouldContain(note => note.Contains(@"$(LibPath)\Lib.csproj", StringComparison.Ordinal));
        graph.Notes.ShouldContain(note => note.StartsWith(LIBRARY, StringComparison.Ordinal));
    }

    [Fact]
    public void MsBuild_ADeletedProjectStillAffectsItsUsers()
    {
        var graph = CreateGraph(new() { [APP] = Projects.Referencing("../../Lib/src/Lib.csproj") });

        graph.GetUsersOfFile(LIBRARY).ShouldBe([APP]);
    }

    [Fact]
    public void Npm_ReadsLocalPackages()
    {
        var graph = CreateGraph(new()
        {
            ["src/A/ui/src/package.json"] = """{ "dependencies": { "sdk": "file:../../sdk/src", "vue": "^3.5.0" }, "devDependencies": { "tools": "link:../../tools" } }""",
            ["src/A/sdk/src/package.json"] = "{}",
            ["src/A/tools/package.json"] = """{ "dependencies": [] }""",
            ["src/A/broken/package.json"] = "{",
        });

        graph.GetUsersOfProject("src/A/sdk/src/package.json").ShouldBe(["src/A/ui/src/package.json"]);
        graph.GetUsersOfProject("src/A/tools/package.json").ShouldBe(["src/A/ui/src/package.json"]);
        graph.Notes.Single().ShouldStartWith("src/A/broken/package.json");
    }

    [Fact]
    public void Manual_KnowsItemsFilesFoldersAndPatterns()
    {
        var graph = CreateGraph(
            new()
            {
                [APP] = Projects.Referencing(),
                [LIBRARY] = Projects.Referencing(),
                ["docs/a.json"] = string.Empty,
                ["assets/logo.png"] = string.Empty,
                ["data/x/1.csv"] = string.Empty,
            },
            """["src/A/Lib/", "docs/a.json", "assets", "data/**/*.csv"]""");

        graph.Errors.ShouldBeEmpty();
        graph.GetUsersOfItem("src/A/Lib").ShouldBe(["src/A/App"]);
        graph.GetUsersOfFile("docs/a.json").ShouldBe(["src/A/App"]);
        graph.GetUsersOfFile("assets/new.png").ShouldBe(["src/A/App"]);
        graph.GetUsersOfFile("data/y/2.csv").ShouldBe(["src/A/App"]);
    }

    [Theory]
    [InlineData("src/A/Nothing", "is no item and no file of the repository")]
    [InlineData("src/a/lib", "did you mean 'src/A/Lib'?")]
    [InlineData("nothing/**", "is no item and no file of the repository")]
    [InlineData("../other", "is no item and no file of the repository")]
    [InlineData("src/A", "contains the item itself")]
    [InlineData("src/A/App", "contains the item itself")]
    [InlineData(".", "contains the item itself")]
    public void Manual_RefusesADependencyThatWouldNeverCount(string dependency, string expected)
    {
        var graph = CreateGraph(
            new() { [APP] = Projects.Referencing(), [LIBRARY] = Projects.Referencing() },
            $"""["{dependency}"]""");

        graph.Errors.Single().ShouldContain(expected);
    }

    private static DependencyGraph CreateGraph(Dictionary<string, string> files, string dependencies = "[]")
    {
        var configuration = TriggersConfigurationReader.Read($$"""{ "items": [{ "path": "src/A/App", "dependencies": {{dependencies}} }] }""");
        var snapshot = new MemorySnapshot(files);
        return Graphs.Create(snapshot, configuration, RepositoryItems.Create(snapshot, configuration));
    }
}
