using System.Diagnostics.CodeAnalysis;
using System.Net;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.AspNetCore.Mvc;

namespace _42.Platform.Storyteller.Api.ErrorHandling;

// Client errors raised as exceptions. The response carries the message and the error code, never exception details.
public static class ErrorResponseMapping
{
    public static bool TryMap(Exception exception, out HttpStatusCode statusCode, [NotNullWhen(true)] out ErrorResponse? response)
    {
        (statusCode, var errorCode) = exception switch
        {
            AccessDeniedException e => (HttpStatusCode.Forbidden, e.ErrorCode),
            StepUpRequiredException e => (HttpStatusCode.Unauthorized, e.ErrorCode),
            NotFoundException e => (HttpStatusCode.NotFound, e.ErrorCode),
            TargetDeletedException e => (e.AsConflict ? HttpStatusCode.Conflict : HttpStatusCode.NotFound, e.ErrorCode),
            ConflictException e => (HttpStatusCode.Conflict, e.ErrorCode),
            SchemaConcurrencyException or TemplateConcurrencyException => (HttpStatusCode.Conflict, ErrorCodes.Conflict),
            InvalidInputException e => (HttpStatusCode.BadRequest, e.ErrorCode),
            MachineAccessNotSupportedException e => (HttpStatusCode.BadRequest, e.ErrorCode),
            KeyValueImportInvalidException e => (HttpStatusCode.BadRequest, e.ErrorCode),
            PreconditionFailedException e => (HttpStatusCode.PreconditionFailed, e.ErrorCode),
            FailedDependencyException e => (HttpStatusCode.FailedDependency, e.ErrorCode),
            FeatureNotConfiguredException e => (HttpStatusCode.NotImplemented, e.ErrorCode),
            ServiceUnavailableException e => (HttpStatusCode.ServiceUnavailable, e.ErrorCode),
            JsonPatchException { Kind: JsonPatchFailureKind.TestFailed } e => (HttpStatusCode.PreconditionFailed, e.ErrorCode),
            JsonPatchException e => (HttpStatusCode.BadRequest, e.ErrorCode),
            _ => (HttpStatusCode.InternalServerError, null),
        };

        if (errorCode is null)
        {
            response = null;
            return false;
        }

        response = new ErrorResponse(exception.Message)
        {
            ErrorCode = errorCode,
            Hint = exception.TryGetErrorHint(),
            Details = DetailsOf(exception),
        };
        return true;
    }

    public static IActionResult ToActionResult(Exception exception)
    {
        if (!TryMap(exception, out var statusCode, out var response))
        {
            throw new ArgumentException($"The exception {exception.GetType().Name} has no client error mapping.", nameof(exception));
        }

        return new ObjectResult(response) { StatusCode = (int)statusCode };
    }

    // The failing items of an import, the problems of invalid project settings, the current version of project settings
    // whose If-Match named another, and the deletion notice of a deleted target (without its actor for a machine).
    private static object? DetailsOf(Exception exception)
    {
        return exception switch
        {
            KeyValueImportInvalidException e => e.Items,
            StepUpRequiredException e => new StepUpDetails(e.MaxAgeSeconds),
            ProjectSettingsInvalidException e => e.Problems,
            ProjectSettingsPreconditionFailedException e => new ProjectSettingsVersionDetails(e.CurrentVersion),
            TargetDeletedException e => DeletedTargetDetails.Of(e),
            _ => null,
        };
    }
}
