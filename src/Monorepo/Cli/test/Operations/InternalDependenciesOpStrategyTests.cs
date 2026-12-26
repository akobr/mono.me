using System.IO.Abstractions.TestingHelpers;
using _42.Monorepo.Cli.Cache;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Model.Records;
using _42.Monorepo.Cli.Operations.Strategies;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Operations;

public class InternalDependenciesOpStrategyTests
{
    [Fact]
    public async Task ReferencesWithBackslashes_AreResolvedOnEverySystem()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.GetFullPath("/repo");
        var project = fileSystem.Path.Combine(root, "src", "Area", "App");
        fileSystem.AddFile(
            fileSystem.Path.Combine(project, "src", "App.csproj"),
            new MockFileData("""<Project><ItemGroup><ProjectReference Include="..\..\Library\src\Library.csproj" /></ItemGroup></Project>"""));

        var record = new ProjectRecord(project, new WorksteadRecord(fileSystem.Path.Combine(root, "src", "Area"), new RepositoryRecord(root)));
        var item = Mock.Of<IItem>(i => i.Record == record);

        var dependencies = await new InternalDependenciesOpStrategy(fileSystem, new FileContentCache(fileSystem))
            .OperateAsync(item, TestContext.Current.CancellationToken);

        var dependency = dependencies.ShouldHaveSingleItem();
        dependency.Name.ShouldBe("Library.csproj");
        dependency.RepoRelativePath.ShouldBe("src/Area/Library/src/Library.csproj");
    }
}
