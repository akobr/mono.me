using System.IO.Abstractions;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Model.Records;
using _42.Monorepo.Cli.Scripting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Scripting;

public class ScriptingServiceTests
{
    private readonly FileSystem _fileSystem = new();
    private readonly ScriptingService _service;

    public ScriptingServiceTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["types:dotnet-project:scripts:test"] = "type-test",
                ["types:dotnet-project:scripts:pack"] = "type-pack",
                ["items:0:path"] = "src/Area",
                ["items:0:scripts:pack"] = "area-pack",
                ["items:1:path"] = "src/Area/Own",
                ["items:1:scripts:test"] = "own-test",
            })
            .Build();

        _service = new ScriptingService(
            _fileSystem,
            Options.Create(new MonoRepoOptions { Scripts = { ["lint"] = "repo-lint" } }),
            new ItemFullOptionsProvider(new ItemOptionsProvider(configuration), new TypeOptionsProvider(configuration)));
    }

    [Theory]
    [InlineData("Own", "test", "own-test")]
    [InlineData("Other", "test", "type-test")]
    [InlineData("Other", "pack", "area-pack")]
    [InlineData("Other", "lint", "repo-lint")]
    [InlineData("Other", "unknown", null)]
    public void FindScript_TakesTheNearestItemAndThenTheType(string project, string script, string? expected)
    {
        _service.FindScript(BuildProject(project), script).ShouldBe(expected);
    }

    [Fact]
    public async Task ExecuteScript_ReturnsTheExitCodeOfAQuickScript()
    {
        // A process that has already ended used to return 40 instead of its exit code.
        (await _service.ExecuteScriptAsync("exit 7", cancellationToken: TestContext.Current.CancellationToken)).ShouldBe(7);
    }

    [Fact]
    public async Task ExecuteScript_WithAnUnknownShell_IsAnInputError()
    {
        var service = new ScriptingService(
            _fileSystem,
            Options.Create(new MonoRepoOptions { Shell = "no-such-shell" }),
            Mock.Of<IItemFullOptionsProvider>(p => p.GetAllOptions() == Array.Empty<IItemFullOption>()));

        (await service.ExecuteScriptAsync("exit 0", cancellationToken: TestContext.Current.CancellationToken))
            .ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
    }

    [Fact]
    public async Task ExecuteScript_ChangesTheEnvironmentOfTheScript()
    {
        const string removed = "MREPO_TEST_REMOVED";
        var record = new RepositoryRecord(MonorepoDirectoryFunctions.GetMonorepoRootDirectory());
        var item = new Mock<IItem>();
        item.SetupGet(i => i.Record).Returns(record);
        item.Setup(i => i.GetExactVersionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ExactVersions());

        Environment.SetEnvironmentVariable(removed, "x");

        try
        {
            var context = new ScriptContext(item.Object, script: $"if ($env:{removed} -or $env:MREPO_TEST_ADDED -ne 'a') {{ exit 1 }}; exit 7")
            {
                Environment = new Dictionary<string, string?> { [removed] = null, ["MREPO_TEST_ADDED"] = "a" },
            };

            (await _service.ExecuteScriptAsync(context, TestContext.Current.CancellationToken)).ShouldBe(7);
        }
        finally
        {
            Environment.SetEnvironmentVariable(removed, null);
        }
    }

    private static IItem BuildProject(string name)
    {
        var repository = new RepositoryRecord(MonorepoDirectoryFunctions.GetMonorepoRootDirectory());
        var area = new WorksteadRecord(Path.Combine(repository.Path, "src", "Area"), repository);
        var record = new ProjectRecord(Path.Combine(area.Path, name), area);
        return Mock.Of<IItem>(i => i.Record == record);
    }
}
