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
                """<None Include="%2E%2E/%2E%2E/Lib/data/escaped%20name.json" />""",
                """<None Include="../../Lib/data/caf%E9%2.json" />""",
                """<Compile Include="..\src\Own.cs" />""",
                """<PackageReference Include="Some.Package" />""",
                """<Using Include="System.IO" />"""),
        });

        graph.GetUsersOfFile("src/A/Lib/data/catalog.json").ShouldBe([APP]);
        graph.GetUsersOfFile("docs/a/b.md").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/data/escaped name.json").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/data/caf\u00E9%2.json").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/App/src/Own.cs").ShouldBeEmpty();
        graph.GetUsersOfFile("System.IO").ShouldBeEmpty();
    }

    [Fact]
    public void MsBuild_ReadsImports()
    {
        var graph = CreateGraph(new()
        {
            [APP] = """
                <Project>
                  <Import Project="..\..\Lib\build\Lib.targets" />
                  <Import Project="../../Lib/build/A.props; ../../Lib/build/B%3B.props" />
                  <Import Project="Sdk.props" Sdk="X" />
                </Project>
                """,
        });

        graph.GetUsersOfFile("src/A/Lib/build/Lib.targets").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/build/A.props").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/build/B;.props").ShouldBe([APP]);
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
    public void MsBuild_IgnoresTheCaseOfAPath()
    {
        // It builds on Windows, and Linux is not the place to find out by a build that never starts.
        var graph = CreateGraph(new()
        {
            [APP] = Projects.Containing(
                """<ProjectReference Include="..\..\lib\src\LIB.csproj" />""",
                """<ProjectReference Include="..\..\plugins\*\*.CSPROJ" />""",
                """<None Include="..\..\lib\Data\Catalog.json" />""",
                """<None Include="..\..\LIB\assets\" />"""),
            [LIBRARY] = Projects.Referencing(),
            ["src/A/Plugins/One/One.csproj"] = Projects.Referencing(),
            ["src/A/Lib/data/catalog.json"] = "{}",
            ["src/A/Lib/assets/logo.png"] = string.Empty,
        });

        graph.GetUsersOfProject(LIBRARY).ShouldBe([APP]);
        graph.GetUsersOfProject("src/A/Plugins/One/One.csproj").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/data/catalog.json").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/assets/new.png").ShouldBe([APP]);
    }

    [Fact]
    public void MsBuild_FollowsAReferenceToABuildScript()
    {
        var graph = CreateGraph(new()
        {
            [APP] = Projects.Containing("""<ProjectReference Include="..\..\..\..\build\generate.proj" />"""),
            ["build/generate.proj"] = "<Project />",
        });

        graph.GetUsersOfFile("build/generate.proj").ShouldBe([APP]);
        graph.Notes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""<ProjectReference Include="..\..\..\..\external\lib\src\Lib.csproj" />""")]
    [InlineData("""<None Include="..\..\..\..\external\lib\data\a.json" />""")]
    [InlineData("""<None Include="..\..\..\..\external\lib\**\*.json" />""")]
    [InlineData("""<None Include="..\..\..\..\External\Lib\data\" />""")]
    public void MsBuild_AFileOfASubmoduleIsTheSubmodule(string item)
    {
        // The commit has a submodule as one entry, and its new version changes only this entry.
        var graph = CreateGraph(new() { [APP] = Projects.Containing(item), ["external/lib"] = string.Empty });

        graph.GetUsersOfFile("external/lib").ShouldBe([APP]);
    }

    [Theory]
    [InlineData("""<ProjectReference Include="..\..\..\..\external\lib\src\Lib.csproj" />""")]
    [InlineData("""<None Include="..\..\..\..\External\Lib\data\a.json" />""")]
    [InlineData("""<None Include="..\..\..\..\external\lib\**\*.json" />""")]
    public void MsBuild_ARemovedSubmoduleStillAffectsItsUsers(string item)
    {
        var graph = CreateGraph(new() { [APP] = Projects.Containing(item), ["external/other/readme.md"] = string.Empty });

        graph.GetUsersOfFile("external/lib").ShouldBe([APP]);
    }

    [Theory]
    [InlineData("""<ProjectReference Include="..\..\lib\src\LIB.csproj" />""", LIBRARY)]
    [InlineData("""<ProjectReference Include="..\..\lib\*\*.csproj" />""", LIBRARY)]
    [InlineData("""<None Include="..\..\lib\Data\Catalog.json" />""", "src/A/Lib/data/catalog.json")]
    [InlineData("""<None Include="..\..\lib\Assets\" />""", "src/A/Lib/assets/logo.png")]
    public void MsBuild_ADeletedFileInAnotherCaseStillAffectsItsUsers(string item, string deletedFile)
    {
        var graph = CreateGraph(new() { [APP] = Projects.Containing(item) });

        graph.GetUsersOfFile(deletedFile).ShouldBe([APP]);
    }

    [Fact]
    public void MsBuild_ManyFilesOfOtherFoldersTakeLittleMemory()
    {
        // The files of restored packages, which old project files import, and shared code. As regular expressions they took 1 MB
        // each, so a plan of 500 projects took 28 GB.
        var imports = string.Concat(Enumerable.Range(0, 10).Select(index => $"""<Import Project="..\..\..\packages\Package.{index}\build\net45\Package.{index}.props" />"""));
        var links = string.Concat(Enumerable.Range(0, 10).Select(index => $"""<Compile Include="..\..\..\shared\Library.{index}\**\*.cs" />"""));
        var projects = Enumerable.Range(0, 20).ToDictionary(
            index => $"src/A/P{index}/P{index}.csproj",
            _ => $"<Project>{imports}<ItemGroup>{links}</ItemGroup></Project>");
        var before = GC.GetAllocatedBytesForCurrentThread();

        var graph = CreateGraph(projects);
        var users = graph.GetUsersOfFile("Packages/package.1/build/net45/package.1.props").ToList();
        var linkUsers = graph.GetUsersOfFile("shared/library.1/a/b.cs").ToList();
        var otherUsers = graph.GetUsersOfFile("src/A/P1/Code.cs").ToList();

        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(20_000_000);
        users.Count.ShouldBe(20);
        linkUsers.Count.ShouldBe(20);
        otherUsers.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$(ProjectDir)")]
    [InlineData("$(ProjectDir)/")]
    [InlineData(@"$(MSBuildThisFileDirectory)\")]
    [InlineData("$(MSBuildProjectDirectory)/")]
    public void MsBuild_KnowsTheFolderOfTheProject(string folder)
    {
        // Many projects write a slash after a property that ends with one.
        var graph = CreateGraph(new()
        {
            [APP] = $"""
                <Project>
                  <Import Project="{folder}../../Lib/build/Lib.targets" />
                  <ItemGroup>
                    <ProjectReference Include="{folder}../../Lib/src/Lib.csproj" />
                    <Compile Include="{folder}../../Lib/Shared.cs" />
                    <None Include="{folder}$(AssemblyName).xml" />
                    <None Include="{folder}$(OutDir)x.dll" />
                  </ItemGroup>
                </Project>
                """,
            [LIBRARY] = Projects.Referencing(),
        });

        graph.GetUsersOfProject(LIBRARY).ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/build/Lib.targets").ShouldBe([APP]);
        graph.GetUsersOfFile("src/A/Lib/Shared.cs").ShouldBe([APP]);
        graph.Notes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""<None Include="$(DataPath)\a.json" />""", @"$(DataPath)\a.json")]
    [InlineData("""<Compile Include="$(SolutionDir)Shared.cs" />""", "$(SolutionDir)Shared.cs")]
    [InlineData("""<None Include="data/$(Name)/../../../a.json" />""", "data/$(Name)/../../../a.json")]
    [InlineData("""<Protobuf Include="$(Protos)/a.proto" />""", "$(Protos)/a.proto")]
    [InlineData("""<None Include="$(SolutionDir)/docs/**" />""", "$(SolutionDir)/docs/**")]
    [InlineData("""<None Include="../$(Name)/a.json" />""", "../$(Name)/a.json")]
    [InlineData("""<Compile Include="$(ProjectDir)\$(Shared)\A.cs" />""", @"$(ProjectDir)\$(Shared)\A.cs")]
    [InlineData("""<None Include="$(MSBuildThisFileDirectory)//$(Shared)/a.json" />""", "$(MSBuildThisFileDirectory)//$(Shared)/a.json")]
    [InlineData("""<Compile Include="$(MSBuildStartupDirectory)/shared/A.cs" />""", "$(MSBuildStartupDirectory)/shared/A.cs")]
    [InlineData("""<None Include="$(MSBuildSharedPath)\a.json" />""", @"$(MSBuildSharedPath)\a.json")]
    [InlineData("""<None Include="$(MSBuildProjectName)/../../a.json" />""", "$(MSBuildProjectName)/../../a.json")]
    [InlineData("""<ProjectReference Include="@(Plugin)" />""", "@(Plugin)")]
    public void MsBuild_SaysWhichFileItCannotFollow(string item, string expected)
    {
        var graph = CreateGraph(new() { [APP] = Projects.Containing(item) });

        graph.Notes.ShouldBe([$"{APP} uses '{expected}', which cannot be followed; add it to the 'dependencies' of the item."]);
    }

    [Theory]
    [InlineData("$(RepoRoot)/build/Lib.targets")]
    [InlineData("$(RepoRoot)Lib.targets")]
    [InlineData("$(SharedTargets)")]
    [InlineData("$(MSBuildThisFileDirectory)/$(Shared)/Lib.targets")]
    public void MsBuild_SaysWhichImportItCannotFollow(string import)
    {
        var graph = CreateGraph(new() { [APP] = $"""<Project><Import Project="{import}" /></Project>""" });

        graph.Notes.Single().ShouldContain(import);
    }

    [Fact]
    public void MsBuild_IsQuietAboutWhatIsNoFileOfTheRepository()
    {
        var graph = CreateGraph(new()
        {
            [APP] = """
                <Project>
                  <Import Project="$(MSBuildExtensionsPath)\x.props" />
                  <Import Project="$(MSBuildExtensionsPath32)\x.props" />
                  <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
                  <Import Project="$(MSBuildBinPath)\Microsoft.CSharp.targets" />
                  <Import Project="$(MSBuildSDKsPath)/X/Sdk/Sdk.props" />
                  <Import Project="$(MSBuildSdkExtrasTargets)" />
                  <Import Project="$(UserRootDir)\Microsoft.Cpp.$(Platform).user.props" />
                  <Import Project="$(MSBuildProjectExtensionsPath)x.targets" />
                  <Import Project="$(MSBuildProjectFullPath).user" />
                  <Import Project="$(MSBuildThisFileName).targets" />
                  <Import Project="$(NuGetPackageRoot)x/1.0.0/build/x.props" />
                  <Import Project="$(VSToolsPath)\WebApplications\Microsoft.WebApplication.targets" />
                  <Import Project="$(WixTargetsPath)" />
                  <Import Project="$(FSharpTargetsPath)" />
                  <ItemGroup>
                    <InternalsVisibleTo Include="$(AssemblyName).UnitTests" />
                    <Compile Include="$(ProjectDir)Own.cs" />
                    <Compile Include="$(MSBuildProjectDirectory)/Own.cs" />
                    <None Include="$(OutputPath)$(AssemblyName).dll" />
                    <None Include="$(OutDir)/x/y.dll" />
                    <ArtifactReference Include="$(DacPacRootPath)\Extensions\Microsoft\SQLServer\master.dacpac" />
                    <None Include="$(AssemblyName).nuspec" />
                    <None Include="$(MSBuildProjectName).nuspec" />
                    <None Include="$(MSBuildProjectFile)" />
                    <None Include="$(MSBuildThisFile)" />
                    <None Include="$(MSBuildThisFileFullPath)" />
                    <None Include="$(TargetPath)" />
                    <None Include="$(DocumentationFile)" />
                    <None Include="$(PackageReadmeFile)" />
                    <None Include="@(Plugin)" />
                    <None Include="bin\$(Configuration)\net10.0\x.dll" />
                    <None Include="runtimes/$(RuntimeIdentifier)/native/x.dll" />
                  </ItemGroup>
                </Project>
                """,
        });

        graph.Notes.ShouldBeEmpty();
    }

    [Fact]
    public void Npm_AFileOfASubmoduleIsTheSubmodule()
    {
        var graph = CreateGraph(new()
        {
            ["src/A/ui/package.json"] = """{ "dependencies": { "sdk": "file:../../../external/sdk/src" } }""",
            ["external/sdk"] = string.Empty,
        });

        graph.GetUsersOfFile("external/sdk").ShouldBe(["src/A/ui/package.json"]);
    }

    [Fact]
    public void Npm_ADeletedPackageStillAffectsItsUsers()
    {
        var graph = CreateGraph(new() { ["src/A/ui/package.json"] = """{ "dependencies": { "sdk": "file:../SDK" } }""" });

        graph.GetUsersOfFile("src/A/sdk/package.json").ShouldBe(["src/A/ui/package.json"]);
    }

    [Fact]
    public void Npm_ReadsLocalPackages()
    {
        var graph = CreateGraph(new()
        {
            ["src/A/ui/src/package.json"] = """{ "dependencies": { "sdk": "file:../../SDK/src", "vue": "^3.5.0" }, "devDependencies": { "tools": "link:../../tools" } }""",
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
