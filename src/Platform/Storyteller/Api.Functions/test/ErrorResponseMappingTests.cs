using System.Net;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Configuring;

using Microsoft.AspNetCore.Mvc;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class ErrorResponseMappingTests
{
    public static TheoryData<Exception, HttpStatusCode, string> ClientErrors => new()
    {
        { new AccessDeniedException("no role"), HttpStatusCode.Forbidden, ErrorCodes.AccessDenied },
        { new NotFoundException("missing"), HttpStatusCode.NotFound, ErrorCodes.NotFound },
        { new ConflictException("duplicate"), HttpStatusCode.Conflict, ErrorCodes.Conflict },
        { new ConflictException("last owner", ErrorCodes.LastOwner), HttpStatusCode.Conflict, ErrorCodes.LastOwner },
        { new SchemaConcurrencyException("web", "default", "exe", 3), HttpStatusCode.Conflict, ErrorCodes.Conflict },
        { new TemplateConcurrencyException("web", "default", "exe", 3), HttpStatusCode.Conflict, ErrorCodes.Conflict },
        { new InvalidInputException("bad name", ErrorCodes.InvalidName), HttpStatusCode.BadRequest, ErrorCodes.InvalidName },
        { new InvalidInputException("title too long", ErrorCodes.InvalidAnnotation), HttpStatusCode.BadRequest, ErrorCodes.InvalidAnnotation },
        { new InvalidInputException("bad key", ErrorCodes.InvalidKey), HttpStatusCode.BadRequest, ErrorCodes.InvalidKey },
        { new InvalidInputException("bad pattern", ErrorCodes.InvalidQuery), HttpStatusCode.BadRequest, ErrorCodes.InvalidQuery },
        { new MachineAccessNotSupportedException("no key to reset"), HttpStatusCode.BadRequest, ErrorCodes.MachineAccessNotSupported },
        { new FeatureNotConfiguredException("no provider", ErrorCodes.MachineAccessNotConfigured), HttpStatusCode.NotImplemented, ErrorCodes.MachineAccessNotConfigured },
        { new ConflictException("deleted", ErrorCodes.AnnotationDeleted), HttpStatusCode.Conflict, ErrorCodes.AnnotationDeleted },
        { new ConflictException("active", ErrorCodes.AnnotationNotDeleted), HttpStatusCode.Conflict, ErrorCodes.AnnotationNotDeleted },
        { new JsonPatchException("stale", JsonPatchFailureKind.TestFailed, 0), HttpStatusCode.PreconditionFailed, ErrorCodes.PatchTestFailed },
        { new JsonPatchException("unknown op", JsonPatchFailureKind.Invalid), HttpStatusCode.BadRequest, ErrorCodes.PatchInvalid },
        { new JsonPatchException("no path", JsonPatchFailureKind.OperationFailed, 1), HttpStatusCode.BadRequest, ErrorCodes.PatchInvalid },
        { new ProjectSettingsInvalidException([new ProjectSettingsProblem("$.DateFormat", ProjectSettingsRules.DateFormat, "not a format")]), HttpStatusCode.BadRequest, ErrorCodes.InvalidSettings },
        { new ProjectSettingsPreconditionFailedException(7), HttpStatusCode.PreconditionFailed, ErrorCodes.SettingsPreconditionFailed },
    };

    [Theory]
    [MemberData(nameof(ClientErrors))]
    public void TryMap_ClientError_ReturnsStatusAndCodeWithoutDetails(Exception exception, HttpStatusCode expectedStatus, string expectedCode)
    {
        var mapped = ErrorResponseMapping.TryMap(exception, out var statusCode, out var response);

        mapped.ShouldBeTrue();
        statusCode.ShouldBe(expectedStatus);
        response.ShouldNotBeNull();
        response.Message.ShouldBe(exception.Message);
        response.ErrorCode.ShouldBe(expectedCode);
        response.Error.ShouldBeNull();
    }

    [Theory]
    [InlineData(typeof(Exception))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ArgumentException))]
    public void TryMap_OtherException_IsNotMapped(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType, "boom")!;

        var mapped = ErrorResponseMapping.TryMap(exception, out _, out var response);

        mapped.ShouldBeFalse();
        response.ShouldBeNull();
    }

    [Fact]
    public void ToActionResult_FailedTest_Returns412()
    {
        var result = ErrorResponseMapping.ToActionResult(new JsonPatchException("stale", JsonPatchFailureKind.TestFailed, 2));

        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe((int)HttpStatusCode.PreconditionFailed);
        objectResult.Value.ShouldBeOfType<Models.ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.PatchTestFailed);
    }

    // Every problem, with its path and rule; the message names the first one and their count.
    [Fact]
    public void TryMap_InvalidProjectSettings_DetailsEveryProblem()
    {
        ProjectSettingsProblem[] problems =
        [
            new("$.Types.sbt.Color", ProjectSettingsRules.Color, "'beige' is not a color of the catalog."),
            new("$.DateFormat", ProjectSettingsRules.DateFormat, "'yy' is not a date format."),
        ];

        ErrorResponseMapping.TryMap(new ProjectSettingsInvalidException(problems), out _, out var response).ShouldBeTrue();

        response!.Details.ShouldBe(problems);
        response.Message.ShouldBe("The project settings have 2 problems; the first is $.Types.sbt.Color: 'beige' is not a color of the catalog.");
        new ProjectSettingsInvalidException([problems[1]]).Message.ShouldBe("The project settings are not valid: $.DateFormat: 'yy' is not a date format.");
    }

    [Fact]
    public void TryMap_ProjectSettingsPreconditionFailed_DetailsTheCurrentVersion()
    {
        ErrorResponseMapping.TryMap(new ProjectSettingsPreconditionFailedException(7), out _, out var response).ShouldBeTrue();

        response!.Message.ShouldBe("The project settings changed meanwhile; they are at version 7.");
        response.Details.ShouldBe(new Models.ProjectSettingsVersionDetails(7));
        FunctionTestDoubles.ToJsonBody(response.Details).ShouldBe("""{"Version":7}""");
    }

    // A deleted target: 404 (409 for a create of its name) with its notice in Details; a machine's answer leaves out
    // who deleted it.
    [Theory]
    [InlineData(DeletionTargetKind.Organization, false, HttpStatusCode.NotFound, ErrorCodes.OrganizationDeleted)]
    [InlineData(DeletionTargetKind.Project, false, HttpStatusCode.NotFound, ErrorCodes.ProjectDeleted)]
    [InlineData(DeletionTargetKind.View, false, HttpStatusCode.NotFound, ErrorCodes.ViewDeleted)]
    [InlineData(DeletionTargetKind.Organization, true, HttpStatusCode.Conflict, ErrorCodes.OrganizationDeleted)]
    [InlineData(DeletionTargetKind.Project, true, HttpStatusCode.Conflict, ErrorCodes.ProjectDeleted)]
    public void TryMap_TargetDeleted_DetailsTheNotice(DeletionTargetKind kind, bool asConflict, HttpStatusCode expectedStatus, string expectedCode)
    {
        var notice = DeletedNotice(kind);

        ErrorResponseMapping.TryMap(new TargetDeletedException(notice, asConflict), out var statusCode, out var response).ShouldBeTrue();

        statusCode.ShouldBe(expectedStatus);
        response!.ErrorCode.ShouldBe(expectedCode);
        var details = response.Details.ShouldBeOfType<Models.DeletedTargetDetails>();
        details.Kind.ShouldBe(kind);
        details.Organization.ShouldBe(notice.Organization);
        details.Project.ShouldBe(notice.Project);
        details.View.ShouldBe(notice.View);
        details.DeletionId.ShouldBe(notice.DeletionId);
        details.DeletedAt.ShouldBe(notice.DeletedAt);
        details.DeletedBy.ShouldBe(notice.DeletedBy);
        details.PurgeAfter.ShouldBe(notice.PurgeAfter);
    }

    [Fact]
    public void TryMap_TargetDeletedForAMachine_LeavesOutWhoDeletedIt()
    {
        var exception = new TargetDeletedException(DeletedNotice(DeletionTargetKind.View)).WithoutActor();

        ErrorResponseMapping.TryMap(exception, out var statusCode, out var response).ShouldBeTrue();

        statusCode.ShouldBe(HttpStatusCode.NotFound);
        response!.ErrorCode.ShouldBe(ErrorCodes.ViewDeleted);
        response.Details.ShouldBeOfType<Models.DeletedTargetDetails>().DeletedBy.ShouldBeNull();
        var json = FunctionTestDoubles.ToJsonBody(response.Details);
        json.ShouldNotContain("DeletedBy");
        json.ShouldNotContain("ada");
        json.ShouldContain("\"DeletionId\":\"0193a1b2c3d47e8f9a0b1c2d3e4f5a6b\"");
    }

    [Fact]
    public void ToActionResult_UnmappedException_Throws()
    {
        Should.Throw<ArgumentException>(() => ErrorResponseMapping.ToActionResult(new InvalidOperationException("boom")));
    }

    private static DeletionNotice DeletedNotice(DeletionTargetKind kind) => new()
    {
        Kind = kind,
        Organization = "acme",
        Project = kind == DeletionTargetKind.Organization ? null : "web",
        View = kind == DeletionTargetKind.View ? "staging" : null,
        DeletionId = "0193a1b2c3d47e8f9a0b1c2d3e4f5a6b",
        DeletedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
        DeletedBy = AuditActor.Account("ada", "Ada"),
        PurgeAfter = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero),
    };
}
