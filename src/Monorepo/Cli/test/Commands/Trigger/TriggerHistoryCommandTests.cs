using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Commands.Trigger;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Planning;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Commands.Trigger;

public class TriggerHistoryCommandTests
{
    private readonly Mock<ITriggerHistoryService> _historyService = new();
    private readonly Mock<ICommandContext> _context = new();
    private readonly MockFileSystem _fileSystem = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly CancellationTokenSource _stopping = new();
    private HistoryRequest? _request;

    public TriggerHistoryCommandTests()
    {
        _historyService
            .Setup(service => service.Replay(It.IsAny<HistoryRequest>(), _stopping.Token))
            .Callback((HistoryRequest request, CancellationToken _) => _request = request)
            .Returns((HistoryRequest request, CancellationToken _) => new TriggerHistory { Context = new PlanContext(request.Kind) { Branch = "main" }, To = "head", Filter = request.Filter });
    }

    [Fact]
    public async Task WithoutOptions_ItReplaysPushesToTheDefaultBranch()
    {
        (await RunAsync()).ShouldBe(ExitCodes.SUCCESS);

        _request.ShouldBe(new HistoryRequest());
        _output.ToString().ShouldStartWith("Replayed as pushes to 'main', commit by commit. This is what should have started, not what really ran.");
    }

    [Fact]
    public async Task EveryOptionReachesTheReplay()
    {
        (await RunAsync("v1..main", "--as", "pull-request", "--target", "main", "--source", "feat/a", "--as-one", "-i", "./src\\Shop/", "-e", "verify"))
            .ShouldBe(ExitCodes.SUCCESS);

        _request.ShouldBe(new HistoryRequest
        {
            Range = "v1..main",
            Kind = TriggerKind.PullRequest,
            Target = "main",
            Source = "feat/a",
            AsOne = true,
            Filter = new HistoryFilter { Item = "src/Shop", Event = "verify" },
        });
    }

    [Theory]
    [InlineData("push")]
    [InlineData("PUSH")]
    public async Task APushCanHaveAnotherBranch(string kind)
    {
        await RunAsync("--as", kind, "--branch", "release/1");

        _request.ShouldBe(new HistoryRequest { Branch = "release/1" });
    }

    [Theory]
    [InlineData("'tag' is no kind of a trigger.", "--as", "tag")]
    [InlineData("--branch is the branch of a push.", "--as", "pull-request", "--branch", "main")]
    [InlineData("--source and --target are the branches of a pull request", "--target", "main")]
    [InlineData("--source and --target are the branches of a pull request", "--as", "push", "--source", "feat/a")]
    [InlineData("--branch is empty.", "--branch", "")]
    [InlineData("--item is empty.", "--item", " ")]
    [InlineData("The range is empty.", "")]
    [InlineData("--json is empty.", "--json", "")]
    [InlineData("--html is empty.", "--html", " ")]
    [InlineData("--json and --html are the same file.", "--json", "out/a.txt", "--html", "./out/a.txt")]
    public async Task WhatDoesNotFitIsRefused(string expected, params string[] arguments)
    {
        (await RunAsync(arguments)).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        _error.ToString().ShouldStartWith($"Error: {expected}");
        _request.ShouldBeNull();
    }

    [Fact]
    public async Task TwoNamesThatDifferInCaseAreTwoFilesOnlyInSomeFolders()
    {
        // The file system of the test ignores the case only on Windows.
        var areTheSame = OperatingSystem.IsWindows();

        (await RunAsync("--json", "out/a.txt", "--html", "out/A.txt")).ShouldBe(areTheSame ? ExitCodes.ERROR_WRONG_INPUT : ExitCodes.SUCCESS);

        _fileSystem.AllFiles.Count().ShouldBe(areTheSame ? 0 : 2);
        _fileSystem.AllDirectories.ShouldNotContain(path => path.Contains(".mrepo-"));
    }

    [Theory]
    [InlineData("out/a.txt", "out/A.txt")]
    [InlineData("new/Folder/a.txt", "new/folder/a.txt")]
    [InlineData("out/a.txt", "OUT/a.txt")]
    public async Task AFolderThatIgnoresTheCaseHasOneFile(string jsonFile, string htmlFile)
    {
        _fileSystem.Directory.CreateDirectory("out");
        var folders = _fileSystem.AllDirectories.ToList();

        (await RunAsync(CreateFileSystem(StringComparer.OrdinalIgnoreCase), "--json", jsonFile, "--html", htmlFile)).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        _error.ToString().ShouldStartWith("Error: --json and --html are the same file.");
        _request.ShouldBeNull();
        _fileSystem.AllFiles.ShouldBeEmpty();
        _fileSystem.AllDirectories.ShouldBe(folders);
    }

    [Theory]
    [InlineData("out/a.txt", "out/A.txt")]
    [InlineData("new/Folder/a.txt", "new/folder/a.txt")]
    [InlineData("out/a.txt", "OUT/a.txt")]
    public async Task AFolderThatKnowsTheCaseHasTwoFiles(string jsonFile, string htmlFile)
    {
        _fileSystem.Directory.CreateDirectory("out");

        (await RunAsync(CreateFileSystem(StringComparer.Ordinal), "--json", jsonFile, "--html", htmlFile)).ShouldBe(ExitCodes.SUCCESS);

        _fileSystem.AllDirectories.ShouldNotContain(path => path.Contains(".mrepo-"));
    }

    [Fact]
    public async Task WithoutTheRightToTryItNoFileIsReplaced()
    {
        // The files of such a folder can still be writable.
        _fileSystem.File.WriteAllText("a.txt", "old");
        var fileSystem = CreateFileSystem(StringComparer.OrdinalIgnoreCase);
        Mock.Get(fileSystem.Directory).Setup(d => d.CreateDirectory(It.Is<string>(path => path.Contains(".mrepo-")))).Throws(new UnauthorizedAccessException("No access."));

        (await RunAsync(fileSystem, "--json", "a.txt", "--html", "A.txt")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        _error.ToString().ShouldStartWith("Error: --json and --html differ only in case, and '");
        _error.ToString().ShouldContain("does not let mrepo find out whether they are the same file: No access. Choose names that differ in more.");
        _request.ShouldBeNull();
        _fileSystem.File.ReadAllText("a.txt").ShouldBe("old");
    }

    [Fact]
    public async Task ItWritesOnlyTheFilesThatSomebodyAsksFor()
    {
        await RunAsync();
        _fileSystem.AllFiles.ShouldBeEmpty();

        (await RunAsync("-j", "out/history.json", "--html", "out/history.html")).ShouldBe(ExitCodes.SUCCESS);

        _fileSystem.AllFiles.Count().ShouldBe(2);
        _fileSystem.File.ReadAllText("out/history.json").ShouldStartWith("{\n  \"schema\": 1,\n  \"tool\": \"");
        _fileSystem.File.ReadAllText("out/history.html").ShouldStartWith("<!DOCTYPE html>");
        _output.ToString().ShouldContain("Replayed as pushes to 'main'");
    }

    [Fact]
    public async Task AWrongRangeIsAnInputError()
    {
        _historyService.Setup(service => service.Replay(It.IsAny<HistoryRequest>(), _stopping.Token)).Throws(new TriggerException("no commit"));

        (await RunAsync("a..b")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _error.ToString().ShouldStartWith("Error: no commit");
    }

    [Fact]
    public async Task AStoppedReplayWritesNothing()
    {
        _historyService.Setup(service => service.Replay(It.IsAny<HistoryRequest>(), _stopping.Token)).Throws(new OperationCanceledException());

        (await RunAsync("--json", "history.json")).ShouldBe(ExitCodes.WARNING_ABORTED);

        _output.ToString().ShouldBeEmpty();
        _error.ToString().ShouldBeEmpty();
        _fileSystem.AllFiles.ShouldBeEmpty();
    }

    [Fact]
    public async Task ALongTextCanBeStopped()
    {
        // The files are written first, and always as a whole.
        await _stopping.CancelAsync();

        (await RunAsync("--json", "history.json")).ShouldBe(ExitCodes.WARNING_ABORTED);

        _output.ToString().ShouldBeEmpty();
        _fileSystem.AllFiles.Count().ShouldBe(1);
    }

    [Fact]
    public async Task TheWorkingTreeNeedsNoConfiguration()
    {
        _context.Setup(context => context.TryFailedIfInvalid()).Throws(new InvalidOperationException());

        (await RunAsync()).ShouldBe(ExitCodes.SUCCESS);
    }

    private IFileSystem CreateFileSystem(StringComparer folderNames)
    {
        var directory = new Mock<IDirectory>();
        directory.Setup(d => d.Exists(It.IsAny<string>())).Returns((string path) => _fileSystem.AllDirectories.Contains(path, folderNames));
        directory.Setup(d => d.CreateDirectory(It.IsAny<string>())).Returns((string path) => _fileSystem.Directory.CreateDirectory(path));
        directory.Setup(d => d.Delete(It.IsAny<string>())).Callback((string path) => _fileSystem.Directory.Delete(path));
        return Mock.Of<IFileSystem>(f => f.Path == _fileSystem.Path && f.File == _fileSystem.File && f.Directory == directory.Object);
    }

    private Task<int> RunAsync(params string[] arguments)
    {
        return RunAsync(_fileSystem, arguments);
    }

    private async Task<int> RunAsync(IFileSystem fileSystem, params string[] arguments)
    {
        // Through the parser, because the names of the options are what people and scripts use.
        var console = Mock.Of<IConsole>(c => c.Out == _output && c.Error == _error);
        await using var services = new ServiceCollection()
            .AddSingleton(Mock.Of<IExtendedConsole>(c => c.Console == console))
            .AddSingleton(_context.Object)
            .AddSingleton(_historyService.Object)
            .AddSingleton(Mock.Of<IProcessEnvironment>())
            .AddSingleton(fileSystem)
            .AddSingleton(Mock.Of<IHostApplicationLifetime>(lifetime => lifetime.ApplicationStopping == _stopping.Token))
            .BuildServiceProvider();

        using var application = new CommandLineApplication<TriggerHistoryCommand>(console);
        application.Conventions.UseDefaultConventions().UseConstructorInjection(services);
        return await application.ExecuteAsync(arguments, TestContext.Current.CancellationToken);
    }
}
