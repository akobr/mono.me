using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Authentication;
using _42.Platform.Cli.Commands.AccessPoints;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Output.Exceptions;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.UnitTests.Authentication;
using _42.Platform.Cli.UnitTests.Commands.KeyValues;
using _42.Platform.Cli.UnitTests.Configuration;
using _42.Platform.Storyteller.Sdk;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json.Linq;
using Sharprompt;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands;

// sform account points delete, purge, restore and deleted (spec 424-390, 18): the preview first, the key typed again
// (or -y), the normalized key as the confirmation, the default project cleared, and the wait for the purge. The API is a
// strict mock, so a command that stops before a call proves it.
public class AccessPointDeletionCommandsTests
{
    private static readonly string SettingsPath = UserSettingsStoreTests.SettingsPath;
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PurgeAfter = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    private readonly RecordingConsole _console = new();
    private readonly Mock<IAccessApiClient> _api = new(MockBehavior.Strict);
    private readonly MockFileSystem _fileSystem = new(new Dictionary<string, MockFileData>(), MockUnixSupport.Path(@"C:\work"));

    [Fact]
    public async Task Delete_PrintsThePreview_AndSendsTheKeyAsTheConfirmation()
    {
        PreviewOf("acme", DeletionPreviewKind.Organization, "acme.web", "acme.api");
        DeletesInto("acme", Deletion("acme", AccessPointDeletionKind.Organization, projects: ["acme.api", "acme.web"]));
        _console.Input(" ACME ");

        var exitCode = await Delete("Acme").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _api.Verify(api => api.DeleteAccessPointAsync("acme", "acme", It.IsAny<CancellationToken>()), Times.Once);
        _console.Lines.ShouldContain("# Delete the organization 'acme'");
        _console.Lines.ShouldContain("Every project of the organization is deleted with it (2):");
        _console.Lines.ShouldContain("  - acme.api");
        _console.Lines.ShouldContain("  - acme.web");
        _console.Lines.ShouldContain("  Annotations          120");
        _console.Lines.ShouldContain("  Pending invitations  1");
        _console.Lines.ShouldContain("Deleted the organization 'acme' with its 2 projects.");
        _console.Lines.ShouldContain($"It is purged after {AuditConsoleExtensions.FormatTime(PurgeAfter)}; until then restore it with 'sform account points restore acme'.");
        _console.Mock.Verify(console => console.Input(It.Is<InputOptions<string>>(options => options.Message == "Type the key 'acme' to delete the organization 'acme'")), Times.Once);
    }

    [Theory]
    [InlineData("acme.api")]
    [InlineData("web")]
    [InlineData("")]
    public async Task Delete_OfAnotherTypedKey_IsAbortedBeforeTheDelete(string typed)
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        _console.Input(typed);

        var exitCode = await Delete("acme.web").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldContain("Aborted, nothing was deleted.");
        _api.Verify(api => api.DeleteAccessPointAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Delete_WithYes_AsksNothing()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));

        var exitCode = await Delete("acme.web", yes: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Mock.Verify(console => console.Input(It.IsAny<InputOptions<string>>()), Times.Never);
        _console.Lines.ShouldContain("Deleted the project 'acme.web'.");
    }

    // Spec 1.4 of the CLI: no prompt waits on redirected input; the preview has run, the delete has not.
    [Fact]
    public async Task Delete_WithoutATerminal_StopsBeforeTheDelete()
    {
        var console = new RecordingConsole().UseInnerConsole(redirectedInput: true);
        PreviewOf("acme.web", DeletionPreviewKind.Project);

        var exception = await Should.ThrowAsync<InteractionNeededException>(Delete("acme.web", console: console).OnExecuteAsync());

        exception.ExitCode.ShouldBe(ExitCodes.WARNING_INTERACTION_NEEDED);
        console.ErrorLines.ShouldBe(
        [
            "! sform cannot ask for the confirmation of the delete: the input is redirected.",
            "  Pass -y|--yes to delete without asking.",
        ]);
        _api.Verify(api => api.DeleteAccessPointAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(".web")]
    [InlineData("acme.")]
    [InlineData(" . ")]
    [InlineData("  ")]
    public async Task Delete_OfAMalformedKey_IsAWrongInputBeforeAnyCall(string key)
    {
        var exitCode = await Delete(key).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _api.VerifyNoOtherCalls();
    }

    // The key splits at its first dot, as the API and -p split it: a legacy dotted project (a name from before the naming
    // rules) is deleted, restored and purged by its key, dots and all.
    [Fact]
    public async Task Delete_OfALegacyDottedProject_SendsItsWholeKey()
    {
        PreviewOf("acme.web.v2", DeletionPreviewKind.Project);
        DeletesInto("acme.web.v2", Deletion("acme.web.v2"));
        _api.Setup(api => api.RestoreAccessPointAsync("acme.web.v2", "acme.web.v2", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccessPoint { Key = "acme.web.v2" });

        var deleted = await Delete("Acme.Web.V2", yes: true).OnExecuteAsync();
        var restored = await new AccessPointRestoreCommand(_console.Object, _api.Object) { Key = "acme.web.v2" }.OnExecuteAsync();

        deleted.ShouldBe(ExitCodes.SUCCESS);
        restored.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("Deleted the project 'acme.web.v2'.");
        _console.Lines.ShouldContain("Restored the project 'acme.web.v2'.");
        _api.Verify(api => api.DeleteAccessPointAsync("acme.web.v2", "acme.web.v2", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_PurgeNowAndWait_PollsTheDeletionUntilItIsPurged()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now));
        _api.SetupSequence(api => api.GetAccessPointDeletionAsync("acme.web", "d1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purging, purgeRequestedAt: Now, stage: DeletionProgressStage.Data))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purging, purgeRequestedAt: Now, stage: DeletionProgressStage.Keys))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purged, purgeRequestedAt: Now, report: new DeletionReport
            {
                Machines = 3,
                Items = new Dictionary<string, int> { ["rst"] = 100, ["kv"] = 20 },
                Keys = 1,
            }));

        var exitCode = await Delete("acme.web", yes: true, purgeNow: true, wait: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("The purge of the project 'acme.web' starts within a few minutes; once it starts, it can no longer be restored.");
        _console.Lines.ShouldContain("  purging: Data");
        _console.Lines.ShouldContain("  purging: Keys");
        _console.Lines.ShouldContain("The project 'acme.web' is purged.");
        _console.Lines.ShouldContain("Removed 3 machines, 120 items, 1 key.");
        _api.Verify(api => api.GetAccessPointDeletionAsync("acme.web", "d1", It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    public async Task Delete_Wait_OfAFailedPurge_IsAFailureOfTheService()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now));
        var failed = Deletion("acme.web", status: AccessPointDeletionStatus.Failed, purgeRequestedAt: Now);
        failed.Progress = new DeletionProgress { Stage = DeletionProgressStage.Keys, Attempts = 1, LastError = "The vault refused the delete.", NextAttemptAt = PurgeAfter };
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", "d1", It.IsAny<CancellationToken>())).ReturnsAsync(failed);

        var exitCode = await Delete("acme.web", yes: true, purgeNow: true, wait: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_SERVICE_FAILURE);
        _console.Lines.ShouldContain($"The purge of the project 'acme.web' failed: The vault refused the delete. It is tried again after {AuditConsoleExtensions.FormatTime(PurgeAfter)}.");
    }

    [Fact]
    public async Task Delete_Wait_ThatOutlastsTheTimeout_ContinuesOnTheServer()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now));
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", "d1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purging, purgeRequestedAt: Now));

        var command = Delete("acme.web", yes: true, purgeNow: true, wait: true);
        command.TimeoutMinutes = 0;
        var exitCode = await command.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldContain("The purge of the project 'acme.web' is still purging; it continues on the server.");
    }

    // Without --purge-now the purge starts after the restore window: --wait does not wait days for it.
    [Fact]
    public async Task Delete_Wait_WithoutAPurgeRequest_DoesNotWaitForAPurgeAfterTheTimeout()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));

        var exitCode = await Delete("acme.web", yes: true, wait: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldContain($"sform does not wait: the purge of the project 'acme.web' starts after {AuditConsoleExtensions.FormatTime(PurgeAfter)}, later than --timeout allows; --purge-now starts it at once.");
        _api.Verify(api => api.GetAccessPointDeletionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Delete_Wait_OfADeletionRestoredMeanwhile_PurgedNothing()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now));
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", "d1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Restored));

        var exitCode = await Delete("acme.web", yes: true, purgeNow: true, wait: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldContain("The project 'acme.web' was restored meanwhile; nothing was purged.");
    }

    // The deletion of a purged target is gone for another Owner: a 404 without a deletion code ends the wait.
    [Fact]
    public async Task Delete_Wait_OfADeletionThatIsNoLongerReadable_IsPurged()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now));
        _api.SetupSequence(api => api.GetAccessPointDeletionAsync("acme.web", "d1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purging, purgeRequestedAt: Now))
            .ThrowsAsync(AnnotationCommandFixture.Error(404, "NotFound", "No deletion of 'acme.web' was found."));

        var exitCode = await Delete("acme.web", yes: true, purgeNow: true, wait: true).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("The project 'acme.web' is purged; its deletion can no longer be read.");
    }

    // The delete stays when the purge request fails: say so, then the failure goes to Program.
    [Fact]
    public async Task Delete_PurgeNow_ThatIsRefused_SaysTheDeleteStays()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ThrowsAsync(AnnotationCommandFixture.StepUpRequired());

        await Should.ThrowAsync<ApiException>(Delete("acme.web", yes: true, purgeNow: true).OnExecuteAsync());

        _console.Lines.ShouldContain("The project 'acme.web' is deleted, but its purge was not requested.");
    }

    [Fact]
    public async Task Delete_OfTheDefaultProject_ClearsTheStoredDefault()
    {
        StoredAccess("""{"access":{"organizationName":"acme","projectName":"web","viewName":"preview"},"editor":{"editorType":"Vim"}}""");
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));

        var exitCode = await Delete("acme.web", yes: true, effective: new AccessDefaultOptions { OrganizationName = "acme", ProjectName = "web", ViewName = "preview" }).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Stored().ShouldBeJson("""{"editor":{"editorType":"Vim"}}""");
        _console.Lines.ShouldContain("'acme.web' was your default project, so sform cleared it; choose another with 'sform account set'.");
    }

    [Fact]
    public async Task Delete_OfAnOrganization_ClearsADefaultProjectInIt()
    {
        StoredAccess("""{"access":{"organizationName":"Acme","projectName":"web"}}""");
        PreviewOf("acme", DeletionPreviewKind.Organization, "acme.web");
        DeletesInto("acme", Deletion("acme", AccessPointDeletionKind.Organization, projects: ["acme.web"]));

        var exitCode = await Delete("acme", yes: true, effective: new AccessDefaultOptions { OrganizationName = "Acme", ProjectName = "web" }).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Stored().ShouldBeJson("{}");
        _console.Lines.ShouldContain("'Acme.web' was your default project, so sform cleared it; choose another with 'sform account set'.");
    }

    [Theory]
    [InlineData("acme.api")]
    [InlineData("acmeco")]
    public async Task Delete_OfAnotherTarget_KeepsTheDefault(string key)
    {
        const string settings = """{"access":{"organizationName":"acme","projectName":"web","viewName":"default"}}""";
        StoredAccess(settings);
        PreviewOf(key, key.Contains('.') ? DeletionPreviewKind.Project : DeletionPreviewKind.Organization);
        DeletesInto(key, Deletion(key, key.Contains('.') ? AccessPointDeletionKind.Project : AccessPointDeletionKind.Organization));

        var exitCode = await Delete(key, yes: true, effective: new AccessDefaultOptions { OrganizationName = "acme", ProjectName = "web" }).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Stored().ShouldBeJson(settings);
        _console.Lines.ShouldNotContain(line => line.Contains("default project", StringComparison.Ordinal));
    }

    // sform never changes the environment: a default of SFORM_access__* or STORYTELLER_PROJECT gets a note only.
    [Fact]
    public async Task Delete_OfADefaultFromTheEnvironment_NotesItOnly()
    {
        PreviewOf("acme.web", DeletionPreviewKind.Project);
        DeletesInto("acme.web", Deletion("acme.web"));
        var machine = new Mock<IMachineSignIn>();
        machine.SetupGet(signIn => signIn.Settings).Returns(MachineSignInSettings.FromEnvironment(name => name == "STORYTELLER_PROJECT" ? "acme.web" : null));

        var exitCode = await Delete("acme.web", yes: true, effective: new AccessDefaultOptions { OrganizationName = "acme", ProjectName = "web" }, machine: machine.Object).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _fileSystem.File.Exists(SettingsPath).ShouldBeFalse();
        _console.Lines.ShouldContain("Your default project 'acme.web' comes from the SFORM_access__ environment variables, which sform does not change; point them at another project.");
        _console.Lines.ShouldContain("STORYTELLER_PROJECT names 'acme.web', which sform does not change; point it at another project.");
    }

    [Fact]
    public async Task Purge_OfAPendingDeletion_AsksForTheKey_AndRequestsThePurge()
    {
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", null, It.IsAny<CancellationToken>())).ReturnsAsync(Deletion("acme.web"));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", purgeRequestedAt: Now));
        _console.Input("acme.web");

        var exitCode = await Purge("ACME.web").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain($"The project 'acme.web' was deleted on {AuditConsoleExtensions.FormatTime(Now)} by Ada Lovelace.");
        _console.Lines.ShouldContain("The purge of the project 'acme.web' starts within a few minutes; once it starts, it can no longer be restored.");
        _console.Mock.Verify(console => console.Input(It.Is<InputOptions<string>>(options => options.Message == "Type the key 'acme.web' to purge the project 'acme.web' now")), Times.Once);
    }

    [Fact]
    public async Task Purge_OfAnotherTypedKey_IsAbortedBeforeTheRequest()
    {
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", null, It.IsAny<CancellationToken>())).ReturnsAsync(Deletion("acme.web"));
        _console.Input("acme");

        var exitCode = await Purge("acme.web").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_ABORTED);
        _console.Lines.ShouldContain("Aborted, nothing was purged.");
        _api.Verify(api => api.PurgeAccessPointAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Once a purge is requested or has started, nothing is left to restore: the request is repeated without a question.
    [Fact]
    public async Task Purge_OfARequestedPurge_AsksNothing_EvenWithoutATerminal()
    {
        var console = new RecordingConsole().UseInnerConsole(redirectedInput: true);
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purging, purgeRequestedAt: Now));
        _api.Setup(api => api.PurgeAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purging, purgeRequestedAt: Now));

        var exitCode = await Purge("acme.web", console: console).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        console.Lines.ShouldContain("The purge of the project 'acme.web' has started.");
    }

    [Fact]
    public async Task Purge_OfARestoredTarget_IsAWrongInput()
    {
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Restored));

        var exitCode = await Purge("acme.web").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldContain("! The project 'acme.web' is not deleted: it was restored. Delete it first with 'sform account points delete acme.web'.");
        _api.Verify(api => api.PurgeAccessPointAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Purge_OfAPurgedTarget_HasNothingToDo()
    {
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme.web", status: AccessPointDeletionStatus.Purged));

        var exitCode = await Purge("acme.web").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);
        _console.Lines.ShouldContain("The project 'acme.web' is purged already.");
    }

    // For a project of a deleted organization the API answers the organization's deletion.
    [Fact]
    public async Task Purge_OfAProjectOfADeletedOrganization_NamesTheOrganization()
    {
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme.web", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme", AccessPointDeletionKind.Organization));

        var exitCode = await Purge("acme.web").OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldContain("! 'acme.web' is in the deleted organization 'acme': purge the organization with 'sform account points purge acme'.");
        _api.Verify(api => api.PurgeAccessPointAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Purge_Wait_PollsUntilThePurgeEnds()
    {
        _api.Setup(api => api.GetAccessPointDeletionAsync("acme", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme", AccessPointDeletionKind.Organization));
        _api.Setup(api => api.PurgeAccessPointAsync("acme", "acme", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme", AccessPointDeletionKind.Organization, purgeRequestedAt: Now));
        _api.SetupSequence(api => api.GetAccessPointDeletionAsync("acme", "d1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Deletion("acme", AccessPointDeletionKind.Organization, AccessPointDeletionStatus.Purging, purgeRequestedAt: Now))
            .ReturnsAsync(Deletion("acme", AccessPointDeletionKind.Organization, AccessPointDeletionStatus.Purged, purgeRequestedAt: Now));

        var command = Purge("acme", yes: true);
        command.Wait = true;
        var exitCode = await command.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain("The organization 'acme' is purged.");
    }

    [Fact]
    public async Task Restore_SendsTheNormalizedKeyAsTheConfirmation()
    {
        _api.Setup(api => api.RestoreAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccessPoint { Key = "acme.web" });

        var exitCode = await new AccessPointRestoreCommand(_console.Object, _api.Object) { Key = " Acme.Web " }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(["Restored the project 'acme.web'."]);
    }

    [Fact]
    public async Task Restore_OfAnOrganization_SaysItsProjectsDeletedBeforeStayDeleted()
    {
        _api.Setup(api => api.RestoreAccessPointAsync("acme", "acme", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccessPoint { Key = "acme" });

        var exitCode = await new AccessPointRestoreCommand(_console.Object, _api.Object) { Key = "acme" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(
        [
            "Restored the organization 'acme'.",
            "Its projects that were deleted on their own before stay deleted; 'sform account points deleted' lists them.",
        ]);
    }

    // A refusal such as 409 DeletionInProgress goes to Program, which prints its message and hint.
    [Fact]
    public async Task Restore_ThatIsRefused_LeavesTheErrorToProgram()
    {
        _api.Setup(api => api.RestoreAccessPointAsync("acme.web", "acme.web", It.IsAny<CancellationToken>()))
            .ThrowsAsync(AnnotationCommandFixture.Error(409, DeletionErrors.DeletionInProgress, "The purge of the project has started; it can no longer be restored."));

        var exception = await Should.ThrowAsync<ApiException>(new AccessPointRestoreCommand(_console.Object, _api.Object) { Key = "acme.web" }.OnExecuteAsync());

        exception.StatusCode.ShouldBe(409);
    }

    [Fact]
    public async Task Deleted_ListsTheOpenDeletions()
    {
        var project = Deletion("acme.web");
        project.CanRestore = true;
        var organization = Deletion("contoso", AccessPointDeletionKind.Organization, AccessPointDeletionStatus.Purging, purgeRequestedAt: Now);
        _api.Setup(api => api.GetDeletionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new DeletionList { Items = [project, organization] });

        var exitCode = await new AccessPointDeletedCommand(_console.Object, _api.Object).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        var table = _console.Tables.ShouldHaveSingleItem();
        table.Headers.ShouldBe(["Key", "Kind", "Deleted", "By", "Status", "Purged after", "Restorable"]);
        table.Rows.ShouldBe(
        [
            ["acme.web", "project", AuditConsoleExtensions.FormatTime(Now), "Ada Lovelace", "pending", AuditConsoleExtensions.FormatTime(PurgeAfter), "yes"],
            ["contoso", "organization", AuditConsoleExtensions.FormatTime(Now), "Ada Lovelace", "purging", "now, requested", "no"],
        ]);
        _console.Lines.ShouldContain("Restore one with 'sform account points restore <key>', or purge it now with 'sform account points purge <key>'.");
    }

    [Fact]
    public async Task Deleted_WithoutDeletions_SaysSo()
    {
        _api.Setup(api => api.GetDeletionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new DeletionList { Items = [] });

        var exitCode = await new AccessPointDeletedCommand(_console.Object, _api.Object).OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(["# Deleted organizations and projects", "Nothing is deleted."]);
        _console.Tables.ShouldBeEmpty();
    }

    internal static AccessPointDeletion Deletion(
        string key,
        AccessPointDeletionKind kind = AccessPointDeletionKind.Project,
        AccessPointDeletionStatus status = AccessPointDeletionStatus.Pending,
        DateTimeOffset? purgeRequestedAt = null,
        DeletionProgressStage? stage = null,
        DeletionReport? report = null,
        string[]? projects = null)
    {
        return new AccessPointDeletion
        {
            DeletionId = "d1",
            Key = key,
            Kind = kind,
            DeletedAt = Now,
            DeletedBy = new AuditActor { Kind = AuditActorKind.Account, Id = "user_1", Name = "Ada Lovelace" },
            PurgeAfter = PurgeAfter,
            Status = status,
            PurgeRequestedAt = purgeRequestedAt,
            Progress = stage is { } value ? new DeletionProgress { Stage = value } : null,
            Report = report,
            Projects = projects,
        };
    }

    private void PreviewOf(string key, DeletionPreviewKind kind, params string[] projects)
    {
        _api.Setup(api => api.GetAccessPointDeletionPreviewAsync(key, It.IsAny<CancellationToken>())).ReturnsAsync(new DeletionPreview
        {
            Kind = kind,
            Key = key,
            Projects = projects,
            Views = 3,
            Annotations = 120,
            Configurations = 45,
            KeyValues = 10,
            Secrets = 4,
            Machines = 2,
            Members = 5,
            Invitations = 1,
            CountedAt = Now,
        });
    }

    private void DeletesInto(string key, AccessPointDeletion deletion)
    {
        _api.Setup(api => api.DeleteAccessPointAsync(key, key, It.IsAny<CancellationToken>())).ReturnsAsync(deletion);
    }

    private AccessPointDeleteCommand Delete(
        string key,
        bool yes = false,
        bool purgeNow = false,
        bool wait = false,
        AccessDefaultOptions? effective = null,
        IMachineSignIn? machine = null,
        RecordingConsole? console = null)
    {
        return new AccessPointDeleteCommand(
            (console ?? _console).Object,
            _api.Object,
            new UserSettingsStore(_fileSystem, SettingsPath, UserSettingsStoreTests.LegacyPaths()),
            Options.Create(effective ?? new AccessDefaultOptions()),
            machine,
            new ImmediateDeletionPolling(),
            new ManualTimeProvider(Now))
        {
            Key = key,
            Yes = yes,
            PurgeNow = purgeNow,
            Wait = wait,
        };
    }

    private AccessPointPurgeCommand Purge(string key, bool yes = false, RecordingConsole? console = null)
    {
        return new AccessPointPurgeCommand((console ?? _console).Object, _api.Object, new ImmediateDeletionPolling(), new ManualTimeProvider(Now))
        {
            Key = key,
            Yes = yes,
        };
    }

    private void StoredAccess(string json)
    {
        _fileSystem.AddFile(SettingsPath, new MockFileData(json));
    }

    private JObject Stored()
    {
        return JObject.Parse(_fileSystem.File.ReadAllText(SettingsPath));
    }

    // The wait without its delays.
    internal sealed class ImmediateDeletionPolling : DeletionPolling
    {
        protected override Task DelayAsync(TimeSpan delay) => Task.CompletedTask;
    }
}
