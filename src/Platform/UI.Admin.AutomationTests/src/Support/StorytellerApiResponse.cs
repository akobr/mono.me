using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Support;

// The answer of the Storyteller API to StorytellerApi.SendAsync: the status and the body as text.
public sealed record StorytellerApiResponse(int Status, string Body)
{
    public bool IsSuccess => Status is >= 200 and < 300;

    // A 401 StepUpRequired: the API asks for a sign-in within its step-up window (a delete, a restore or a purge of an
    // organization, a project or a view, among others).
    public bool IsStepUpRequired => Status == 401 && ErrorCode() == "StepUpRequired";

    // The body as JSON; null for an empty body.
    public JsonNode? Json()
    {
        return string.IsNullOrWhiteSpace(Body) ? null : JsonNode.Parse(Body);
    }

    // The API's error code of a refusal (ErrorResponse.ErrorCode, e.g. "ProjectDeleted"); null without one.
    public string? ErrorCode()
    {
        try
        {
            return Json()?["ErrorCode"]?.GetValue<string>();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    // The API's message of a refusal (ErrorResponse.Message), else the body; for a log or an exception.
    public string Message()
    {
        try
        {
            return Json()?["Message"]?.GetValue<string>() is { Length: > 0 } message ? message : Body;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return Body;
        }
    }
}
