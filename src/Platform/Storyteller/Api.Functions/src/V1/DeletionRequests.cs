using _42.Platform.Storyteller.Deleting;
using Microsoft.Azure.Functions.Worker.Http;

namespace _42.Platform.Storyteller.Api.V1;

// The checks the lifecycle routes of an organization, a project and a view share (spec 424-390, 13), in the order the
// handlers call them: after the user, the actor and the role, a target the deployment protects or the view default (409),
// then the typed confirmation (400), then the step-up. A new sign-in fixes none of the first, so they come before it.
internal static class DeletionRequests
{
    // Access point keys are stored lower-case, the same way GetAccessPoint reads them.
    public static string NormalizeKey(string key)
    {
        return key.Trim().ToLowerInvariant();
    }

    // The exhibition's organization and project are never deleted or purged while the deployment offers them
    // (ExhibitionDeletionProtection).
    public static void EnsureNotProtected(IDeletionProtection protection, string accessPointKey)
    {
        if (protection.IsProtected(accessPointKey, out var reason))
        {
            throw new ConflictException(reason, ErrorCodes.ExhibitionInUse);
        }
    }

    // The view default always exists: it is never deleted, restored or purged.
    public static void EnsureNotDefaultView(string view)
    {
        if (string.Equals(view.Trim(), Constants.DefaultViewName, StringComparison.Ordinal))
        {
            throw new ConflictException($"The view '{Constants.DefaultViewName}' always exists; it is never deleted.", ErrorCodes.DefaultViewProtected);
        }
    }

    // The person typed the target's name: confirm must be the normalized key of an access point, or the view's name as
    // routed, exactly. The message names the value, which the caller already gave in the path.
    public static void EnsureConfirmed(HttpRequestData request, string expected, string action)
    {
        var confirm = request.Query[Definitions.Parameters.Confirm];

        if (!string.Equals(confirm, expected, StringComparison.Ordinal))
        {
            throw new InvalidInputException(
                string.IsNullOrEmpty(confirm)
                    ? $"Confirm the {action} of '{expected}': send its name in the parameter {Definitions.Parameters.Confirm}."
                    : $"The parameter {Definitions.Parameters.Confirm} names another target than '{expected}'; the {action} is not confirmed.",
                ErrorCodes.ConfirmationRequired);
        }
    }

    // The id of a deletion of the query, or null for the latest one.
    public static string? GetDeletionId(HttpRequestData request)
    {
        var id = request.Query[Definitions.Parameters.Id];
        return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
    }

    // Where the deletion of a 202 is read: the target's route with /deletion and the id. The route of a purge request ends
    // with /purge, which the target's route has not.
    public static string DeletionLocation(HttpRequestData request, string deletionId, bool isPurge)
    {
        var path = request.Url.GetLeftPart(UriPartial.Path).TrimEnd('/');

        if (isPurge && path.LastIndexOf('/') is var slash and > 0)
        {
            path = path[..slash];
        }

        return $"{path}/deletion?{Definitions.Parameters.Id}={Uri.EscapeDataString(deletionId)}";
    }
}
