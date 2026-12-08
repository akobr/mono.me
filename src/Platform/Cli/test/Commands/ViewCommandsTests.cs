using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Commands;
using _42.Platform.Cli.Commands.Views;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.Services.Projects;
using _42.Platform.Cli.UnitTests.Authentication;
using _42.Platform.Cli.UnitTests.Commands.KeyValues;
using _42.Platform.Cli.UnitTests.Configuration;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json.Linq;
using Sharprompt;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// sform story views (spec 424-390, 18): list, create, delete and restore in the project of the context (org1.proj1).
// The view is the argument; default is refused before any call; the stored default view falls back to default.
public class ViewCommandsTests
{
    private const string Org = "org1";
    private const string Project = "proj1";

    private static readonly string SettingsPath = UserSettingsStoreTests.SettingsPath;
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PurgeAfter = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    private readonly RecordingConsole _console = new();
    private readonly Mock<ICommandContext> _context = KeyValueTestContext.Create();
    private readonly Mock<IAnnotationsApiClient> _api = new(MockBehavior.Strict);
    private readonly MockFileSystem _fileSystem = new(new Dictionary<string, MockFileData>(), MockUnixSupport.Path(@"C:\work"));

    [Fact]
    public async Task List_ShowsTheViews()
    {
        _api.Setup(api => api.GetViewsAsync(Org, Project, null, null, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new View { Name = "default", IsDefault = true },
            new View { Name = "preview", IsRegistered = true, Description = "Next release", Created = new AuditStamp { At = Now } },
        ]);

        var exitCode = await new ViewListCommand(_console.Object, _context.Object, _api.Object).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("# Views of org1.proj1");
        var table = _console.Tables.ShouldHaveSingleItem();
        table.Headers.ShouldBe(["Name", "Default", "Registered", "Created", "Description"]);
        table.Rows.ShouldBe(
        [
            ["default", "yes", string.Empty, string.Empty, string.Empty],
            ["preview", string.Empty, "yes", AuditConsoleExtensions.FormatTime(Now), "Next release"],
        ]);
    }

    [Fact]
    public async Task List_IncludeDeleted_ShowsWhenTheyWereDeletedAndArePurged()
    {
        _api.Setup(api => api.GetViewsAsync(Org, Project, null, true, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new View { Name = "default", IsDefault = true },
            new View { Name = "staging", IsRegistered = true, Deletion = new DeletionNotice { Kind = DeletionNoticeKind.View, Organization = Org, Project = Project, View = "staging", DeletedAt = Now, PurgeAfter = PurgeAfter } },
        ]);

        var exitCode = await new ViewListCommand(_console.Object, _context.Object, _api.Object) { IncludeDeleted = true }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        var table = _console.Tables.ShouldHaveSingleItem();
        table.Headers.ShouldBe(["Name", "Default", "Registered", "Created", "Deleted", "Purged after", "Description"]);
        table.Rows[1].ShouldBe(["staging", string.Empty, "yes", string.Empty, AuditConsoleExtensions.FormatTime(Now), AuditConsoleExtensions.FormatTime(PurgeAfter), string.Empty]);
        _console.Lines.ShouldContain("Restore a deleted view with 'sform story views restore <view>' until its purge starts.");
    }

    [Fact]
    public async Task Create_SendsTheNameAndTheDescription()
    {
        ViewCreate? sent = null;
        _api.Setup(api => api.CreateViewAsync(Org, Project, It.IsAny<ViewCreate>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, ViewCreate, CancellationToken>((_, _, body, _) => sent = body)
            .ReturnsAsync(new View { Name = "preview", IsRegistered = true });

        var exitCode = await new ViewCreateCommand(_console.Object, _context.Object, _api.Object) { View = " preview ", Description = " Next release " }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        sent.ShouldNotBeNull();
        sent.Name.ShouldBe("preview");
        sent.Description.ShouldBe("Next release");
        _console.Lines.ShouldContain("Created the view 'preview' in 'org1.proj1'.");
    }

    // A deleted view of the same name: Program prints the message and the restore command.
    [Fact]
    public async Task Create_OfADeletedView_LeavesTheRefusalToProgram()
    {
        _api.Setup(api => api.CreateViewAsync(Org, Project, It.IsAny<ViewCreate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(KeyValueTestContext.Error(System.Net.HttpStatusCode.Conflict, "The view 'preview' is deleted.", DeletionErrors.ViewDeleted));

        var exception = await Should.ThrowAsync<ApiException>(new ViewCreateCommand(_console.Object, _context.Object, _api.Object) { View = "preview" }.OnExecuteAsync());

        exception.IsDeletedTarget().ShouldBeTrue();
    }

    [Theory]
    [InlineData("default")]
    [InlineData("Default")]
    public async Task Delete_OfTheViewDefault_IsRefusedBeforeAnyCall(string view)
    {
        var exitCode = await Delete(view).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldBe(["! The view 'default' belongs to every project and is never deleted."]);
        _api.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Delete_WithoutAView_IsAWrongInput()
    {
        var exitCode = await Delete(" ").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldBe(["! Name the view: sform story views delete <view>."]);
        _api.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Delete_PrintsThePreview_AndSendsTheNameAsTheConfirmation()
    {
        PreviewOf("preview");
        DeletesInto("preview", ViewDeletionOf("preview"));
        _console.Input("PREVIEW");

        var exitCode = await Delete("preview").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _api.Verify(api => api.DeleteViewAsync(Org, Project, "preview", "preview", It.IsAny<CancellationToken>()), Times.Once);
        _console.Lines.ShouldContain("# Delete the view 'preview' of 'org1.proj1'");
        _console.Lines.ShouldContain("  Annotations     12");
        _console.Lines.ShouldNotContain(line => line.Contains("Machines", StringComparison.Ordinal));
        _console.Lines.ShouldContain("Deleted the view 'preview' of 'org1.proj1'.");
        _console.Lines.ShouldContain($"It is purged after {AuditConsoleExtensions.FormatTime(PurgeAfter)}; until then restore it with 'sform story views restore preview -p org1.proj1'.");
        _console.Mock.Verify(console => console.Input(It.Is<InputOptions<string>>(options => options.Message == "Type the view's name 'preview' to delete the view 'preview' of 'org1.proj1'")), Times.Once);
    }

    [Fact]
    public async Task Delete_OfAnotherTypedName_IsAbortedBeforeTheDelete()
    {
        PreviewOf("preview");
        _console.Input("staging");

        var exitCode = await Delete("preview").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldContain("Aborted, nothing was deleted.");
        _api.Verify(api => api.DeleteViewAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Delete_OfTheStoredDefaultView_SetsItBackToDefault()
    {
        _fileSystem.AddFile(SettingsPath, new MockFileData("""{"access":{"organizationName":"org1","projectName":"proj1","viewName":"preview"}}"""));
        PreviewOf("preview");
        DeletesInto("preview", ViewDeletionOf("preview"));

        var exitCode = await Delete("preview", yes: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        JObject.Parse(_fileSystem.File.ReadAllText(SettingsPath))
            .ShouldBeJson("""{"access":{"organizationName":"org1","projectName":"proj1","viewName":"default"}}""");
        _console.Lines.ShouldContain("'preview' was the default view of your default project 'org1.proj1', so sform set it back to 'default'.");
    }

    [Fact]
    public async Task Delete_OfAViewOfAnotherProject_KeepsTheStoredDefault()
    {
        const string settings = """{"access":{"organizationName":"org1","projectName":"other","viewName":"preview"}}""";
        _fileSystem.AddFile(SettingsPath, new MockFileData(settings));
        PreviewOf("preview");
        DeletesInto("preview", ViewDeletionOf("preview"));

        var exitCode = await Delete("preview", yes: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        JObject.Parse(_fileSystem.File.ReadAllText(SettingsPath)).ShouldBeJson(settings);
    }

    [Fact]
    public async Task Delete_PurgeNowAndWait_PollsTheViewDeletion()
    {
        PreviewOf("preview");
        DeletesInto("preview", ViewDeletionOf("preview"));
        _api.Setup(api => api.PurgeViewAsync(Org, Project, "preview", "preview", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewDeletionOf("preview", purgeRequestedAt: Now));
        _api.SetupSequence(api => api.GetViewDeletionAsync(Org, Project, "preview", "v1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ViewDeletionOf("preview", ViewDeletionStatus.Purging, Now))
            .ReturnsAsync(ViewDeletionOf("preview", ViewDeletionStatus.Purged, Now));

        var command = Delete("preview", yes: true);
        command.PurgeNow = true;
        command.Wait = true;
        var exitCode = await command.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("The purge of the view 'preview' of 'org1.proj1' starts within a few minutes; once it starts, it can no longer be restored.");
        _console.Lines.ShouldContain("The view 'preview' of 'org1.proj1' is purged.");
    }

    // The view is the argument; -v may repeat it, never name another one.
    [Theory]
    [InlineData(ExitCodes.ERROR_WRONG_INPUT, "preview", "-v", "staging")]
    [InlineData(ExitCodes.SUCCESS, "preview", "-v", "preview", "-y")]
    public async Task Delete_WithAnotherViewInV_IsRefusedBeforeAnyCall(int expected, params string[] args)
    {
        if (expected == ExitCodes.SUCCESS)
        {
            PreviewOf("preview");
            DeletesInto("preview", ViewDeletionOf("preview"));
        }

        var exitCode = await Application<ViewDeleteCommand>().ExecuteAsync(args, TestContext.Current.CancellationToken);

        exitCode.ShouldBe(expected);

        if (expected == ExitCodes.ERROR_WRONG_INPUT)
        {
            _console.Lines.ShouldBe(["! -v names the view 'staging' and the argument 'preview'; name the view once, as the argument."]);
            _api.VerifyNoOtherCalls();
        }
    }

    [Fact]
    public async Task Restore_SendsTheNameAsTheConfirmation()
    {
        _api.Setup(api => api.RestoreViewAsync(Org, Project, "preview", "preview", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new View { Name = "preview", IsRegistered = true });

        var exitCode = await new ViewRestoreCommand(_console.Object, _context.Object, _api.Object) { View = "preview" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(["Restored the view 'preview' of 'org1.proj1'."]);
    }

    [Fact]
    public async Task Restore_OfTheViewDefault_IsRefusedBeforeAnyCall()
    {
        var exitCode = await new ViewRestoreCommand(_console.Object, _context.Object, _api.Object) { View = "default" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _api.VerifyNoOtherCalls();
    }

    private static ViewDeletion ViewDeletionOf(string view, ViewDeletionStatus status = ViewDeletionStatus.Pending, DateTimeOffset? purgeRequestedAt = null)
    {
        return new ViewDeletion
        {
            DeletionId = "v1",
            Organization = Org,
            Project = Project,
            View = view,
            WasRegistered = true,
            DeletedAt = Now,
            DeletedBy = new AuditActor { Kind = AuditActorKind.Account, Id = "user_1", Name = "Ada Lovelace" },
            PurgeAfter = PurgeAfter,
            Status = status,
            PurgeRequestedAt = purgeRequestedAt,
        };
    }

    private void PreviewOf(string view)
    {
        _api.Setup(api => api.GetViewDeletionPreviewAsync(Org, Project, view, It.IsAny<CancellationToken>())).ReturnsAsync(new DeletionPreview
        {
            Kind = DeletionPreviewKind.View,
            Key = $"{Org}.{Project}.{view}",
            Projects = [],
            Annotations = 12,
            Configurations = 4,
            KeyValues = 3,
            Secrets = 1,
            CountedAt = Now,
        });
    }

    private void DeletesInto(string view, ViewDeletion deletion)
    {
        _api.Setup(api => api.DeleteViewAsync(Org, Project, view, view, It.IsAny<CancellationToken>())).ReturnsAsync(deletion);
    }

    private ViewDeleteCommand Delete(string view, bool yes = false)
    {
        return new ViewDeleteCommand(
            _console.Object,
            _context.Object,
            _api.Object,
            Settings(),
            Options.Create(new AccessDefaultOptions()),
            null,
            new AccessPointDeletionCommandsTests.ImmediateDeletionPolling(),
            BuiltInProjectSettings.Instance,
            new ManualTimeProvider(Now))
        {
            View = view,
            Yes = yes,
        };
    }

    private UserSettingsStore Settings()
    {
        return new UserSettingsStore(_fileSystem, SettingsPath, UserSettingsStoreTests.LegacyPaths());
    }

    private CommandLineApplication<TCommand> Application<TCommand>()
        where TCommand : class
    {
        var services = new ServiceCollection()
            .AddSingleton(_console.Object)
            .AddSingleton(_context.Object)
            .AddSingleton(_api.Object)
            .AddSingleton<IUserSettingsStore>(Settings())
            .AddSingleton(Options.Create(new AccessDefaultOptions()))
            .AddSingleton(Mock.Of<IMachineSignIn>())
            .AddSingleton<DeletionPolling>(new AccessPointDeletionCommandsTests.ImmediateDeletionPolling())
            .AddSingleton<IProjectSettingsProvider>(BuiltInProjectSettings.Instance)
            .AddSingleton<TimeProvider>(new ManualTimeProvider(Now))
            .BuildServiceProvider();
        var app = new CommandLineApplication<TCommand>();
        app.Conventions.UseDefaultConventions().UseConstructorInjection(services);
        return app;
    }
}
