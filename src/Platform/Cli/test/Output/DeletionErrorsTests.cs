using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Commands.Configuration;
using _42.Platform.Cli.Commands.Storyteller;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.UnitTests.Commands;
using _42.Platform.Cli.UnitTests.Commands.KeyValues;
using _42.Platform.Storyteller.Sdk;
using Moq;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Output;

// The refusals about deleted targets and about their delete, restore and purge (spec 424-390, 18): the server's message
// and code, a line of what helps, and the exit code of the status (2 for these 4xx). Both shapes of the error are read:
// an ErrorResponse of an operation that declares the status, and the JSON text of one that does not.
public class DeletionErrorsTests
{
    private const string ProjectMessage = "The project 'acme.web' was deleted on 2026-12-06 10:00:00Z; it is restorable until 2026-12-20 10:00:00Z.";

    private static readonly DateTimeOffset PurgeAfter = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(404, DeletionErrors.OrganizationDeleted, true)]
    [InlineData(404, DeletionErrors.ProjectDeleted, true)]
    [InlineData(404, DeletionErrors.ViewDeleted, true)]
    [InlineData(409, DeletionErrors.ViewDeleted, true)]
    [InlineData(404, "NotFound", false)]
    [InlineData(404, null, false)]
    [InlineData(400, DeletionErrors.ProjectDeleted, false)]
    [InlineData(409, DeletionErrors.DeletionInProgress, false)]
    public void IsDeletedTarget_ReadsBothShapesOfTheError(int status, string? errorCode, bool expected)
    {
        AnnotationCommandFixture.Error(status, errorCode, "message").IsDeletedTarget().ShouldBe(expected);
        KeyValueTestContext.Error((HttpStatusCode)status, "message", errorCode).IsDeletedTarget().ShouldBe(expected && errorCode is not null);
    }

    [Fact]
    public void HintOf_ADeletedProject_NamesTheRestoreCommandAndTheDate()
    {
        var exception = Typed(404, DeletionErrors.ProjectDeleted, ProjectMessage, Notice("Project", "acme", "web"));

        DeletionErrors.HintOf(exception, DeletionErrors.ProjectDeleted)
            .ShouldBe($"An Owner can restore it with 'sform account points restore acme.web' until {AuditConsoleExtensions.FormatTime(PurgeAfter)}.");
    }

    // A project of a deleted organization answers with the organization's notice.
    [Fact]
    public void HintOf_ADeletedOrganization_InTheTextOfThe404_NamesTheOrganization()
    {
        var exception = Plain(404, DeletionErrors.OrganizationDeleted, "The organization 'acme' was deleted.", Notice("Organization", "acme"));

        DeletionErrors.HintOf(exception, DeletionErrors.OrganizationDeleted)
            .ShouldBe($"An Owner can restore it with 'sform account points restore acme' until {AuditConsoleExtensions.FormatTime(PurgeAfter)}.");
    }

    [Fact]
    public void HintOf_ADeletedView_NamesTheViewsCommandWithTheProject()
    {
        var exception = Plain(404, DeletionErrors.ViewDeleted, "The view 'preview' was deleted.", Notice("View", "acme", "web", "preview"));

        DeletionErrors.HintOf(exception, DeletionErrors.ViewDeleted)
            .ShouldBe($"An Administrator of the project can restore it with 'sform story views restore preview -p acme.web' until {AuditConsoleExtensions.FormatTime(PurgeAfter)}.");
    }

    // A machine, or an older API, may send no notice: the command stays, with placeholders.
    [Theory]
    [InlineData(DeletionErrors.OrganizationDeleted, "An Owner can restore it with 'sform account points restore <organization>' until its purge starts.")]
    [InlineData(DeletionErrors.ProjectDeleted, "An Owner can restore it with 'sform account points restore <organization>.<project>' until its purge starts.")]
    [InlineData(DeletionErrors.ViewDeleted, "An Administrator of the project can restore it with 'sform story views restore <view>' until its purge starts.")]
    public void HintOf_ADeletedTargetWithoutANotice_KeepsTheCommand(string errorCode, string expected)
    {
        DeletionErrors.HintOf(AnnotationCommandFixture.Error(404, errorCode, "deleted"), errorCode).ShouldBe(expected);
    }

    [Theory]
    [InlineData(DeletionErrors.DeletionInProgress)]
    [InlineData(DeletionErrors.ExhibitionInUse)]
    [InlineData(DeletionErrors.DefaultViewProtected)]
    [InlineData(DeletionErrors.ConfirmationRequired)]
    [InlineData(DeletionErrors.TargetNotDeleted)]
    public void HintOf_TheLifecycleRefusals_SaysWhatHelps(string errorCode)
    {
        DeletionErrors.HintOf(AnnotationCommandFixture.Error(409, errorCode, "refused"), errorCode).ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("NotFound")]
    [InlineData("AccessDenied")]
    [InlineData(null)]
    public void HintOf_AnyOtherCode_IsNone(string? errorCode)
    {
        DeletionErrors.HintOf(AnnotationCommandFixture.Error(404, errorCode, "x"), errorCode).ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WriteApiError_OfADeletedProject_PrintsTheMessageTheCodeAndTheHint(bool typed)
    {
        var console = new RecordingConsole();
        var notice = Notice("Project", "acme", "web");
        var exception = typed
            ? Typed(404, DeletionErrors.ProjectDeleted, ProjectMessage, notice)
            : Plain(404, DeletionErrors.ProjectDeleted, ProjectMessage, notice);

        var exitCode = console.Object.WriteApiError(exception);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        console.Lines.ShouldBe(
        [
            $"! {ProjectMessage}",
            "Error code: ProjectDeleted",
            $"An Owner can restore it with 'sform account points restore acme.web' until {AuditConsoleExtensions.FormatTime(PurgeAfter)}.",
        ]);
    }

    [Theory]
    [InlineData(409, DeletionErrors.DeletionInProgress, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(409, DeletionErrors.ExhibitionInUse, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(409, DeletionErrors.DefaultViewProtected, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(409, DeletionErrors.TargetNotDeleted, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(400, DeletionErrors.ConfirmationRequired, ExitCodes.ERROR_WRONG_INPUT)]
    public void WriteApiError_OfALifecycleRefusal_KeepsTheExitCodeOfItsStatus(int status, string errorCode, int expected)
    {
        var console = new RecordingConsole();

        var exitCode = console.Object.WriteApiError(AnnotationCommandFixture.Error(status, errorCode, "Refused."));

        exitCode.ShouldBe(expected);
        console.Lines.Count.ShouldBe(3);
        console.Lines[^1].ShouldBe(DeletionErrors.HintOf(AnnotationCommandFixture.Error(status, errorCode, "Refused."), errorCode));
    }

    // --content-only and the GitHub Action: the same lines, plain, on the error output.
    [Fact]
    public void WriteApiErrorLine_OfADeletedView_WritesTheHintOnTheErrorOutput()
    {
        var console = new RecordingConsole().UseInnerConsole(redirectedInput: false);

        var exitCode = console.Object.WriteApiErrorLine(Plain(404, DeletionErrors.ViewDeleted, "The view 'preview' was deleted.", Notice("View", "acme", "web", "preview")));

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        console.ErrorLines.ShouldBe(
        [
            "The view 'preview' was deleted.",
            "Error code: ViewDeleted",
            $"An Administrator of the project can restore it with 'sform story views restore preview -p acme.web' until {AuditConsoleExtensions.FormatTime(PurgeAfter)}.",
        ]);
    }

    // A command that turns a 404 into "not found" lets a deleted target through: the server's message and the hint.
    [Fact]
    public async Task StoryGet_OfADeletedProject_IsNotAMissingAnnotation()
    {
        var fixture = new AnnotationCommandFixture();
        fixture.Api
            .Setup(api => api.GetAnnotationAsync("org1", "proj1", "default", "rst.billing", true, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(Plain(404, DeletionErrors.ProjectDeleted, ProjectMessage, Notice("Project", "org1", "proj1")));

        var exitCode = await new StorytellerGetCommand(fixture.Console.Object, fixture.Context.Object, fixture.Api.Object, Mock.Of<System.IO.Abstractions.IFileSystem>()) { AnnotationKey = "rst.billing" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        fixture.Console.Lines.ShouldContain("Error code: ProjectDeleted");
        fixture.Console.Lines.ShouldNotContain(line => line.Contains("has not been found", StringComparison.Ordinal) || line.Contains("is deleted (", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TryGetAnnotation_OfADeletedView_Throws()
    {
        var api = new Mock<IAnnotationsApiClient>(MockBehavior.Strict);
        api.Setup(client => client.GetAnnotationAsync("org1", "proj1", "preview", "rst.billing", true, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(Plain(404, DeletionErrors.ViewDeleted, "The view 'preview' was deleted.", Notice("View", "org1", "proj1", "preview")));

        var exception = await Should.ThrowAsync<ApiException>(api.Object.TryGetAnnotationAsync("org1", "proj1", "preview", "rst.billing"));

        exception.IsDeletedTarget().ShouldBeTrue();
    }

    [Fact]
    public void ConfigRead_OfADeletedView_IsNotAMissingConfiguration()
    {
        var console = new RecordingConsole();

        var exitCode = ConfigurationReads.WriteReadFailure(console.Object, false, "rst.billing", Plain(404, DeletionErrors.ViewDeleted, "The view 'preview' was deleted.", Notice("View", "org1", "proj1", "preview")));

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        console.Lines.ShouldContain("Error code: ViewDeleted");
        console.Lines.ShouldNotContain("The configuration for 'rst.billing' has not been found.");
    }

    private static JObject Notice(string kind, string organization, string? project = null, string? view = null)
    {
        var notice = new JObject
        {
            ["Kind"] = kind,
            ["Organization"] = organization,
            ["DeletionId"] = "d1",
            ["DeletedAt"] = "2026-12-06T10:00:00+00:00",
            ["DeletedBy"] = new JObject { ["Kind"] = "Account", ["Id"] = "user_1", ["Name"] = "Ada Lovelace" },
            ["PurgeAfter"] = "2026-12-20T10:00:00+00:00",
        };

        if (project is not null)
        {
            notice["Project"] = project;
        }

        if (view is not null)
        {
            notice["View"] = view;
        }

        return notice;
    }

    // An operation that declares the status: the client has read the body into an ErrorResponse.
    private static ApiException Typed(int status, string errorCode, string message, JObject details)
    {
        return new ApiException<ErrorResponse>(
            $"HTTP {status}",
            status,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new ErrorResponse { ErrorCode = errorCode, Message = message, Details = details },
            null);
    }

    // An operation that does not: the body stays as text.
    private static ApiException Plain(int status, string errorCode, string message, JObject details)
    {
        var body = new JObject { ["Message"] = message, ["ErrorCode"] = errorCode, ["Details"] = details };
        return new ApiException("The HTTP status code of the response was not expected.", status, body.ToString(), new Dictionary<string, IEnumerable<string>>(), null);
    }
}
