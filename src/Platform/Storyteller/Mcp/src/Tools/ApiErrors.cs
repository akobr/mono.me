using ModelContextProtocol.Protocol;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.Tools;

// Turns an SDK ApiException into an isError tool result the model can act on. The API's message and hint are copied
// only where they are safe: a 500 can carry a raw storage or vault message, and a 422 binding error can quote an
// evaluated secret. A stack trace (ErrorResponse.Error), Details and the raw response are never copied. The step-up is
// told by the SDK (StepUp.IsStepUpRequired), also from a body the client left as text; nothing of that text is copied.
public static class ApiErrors
{
    public const string BindingMessage = "A binding could not be evaluated.";
    public const string ServerMessage = "The Storyteller API failed. Try again later.";

    public const string UnauthorizedMessage =
        "The Storyteller API did not accept the token the MCP server got for the person from its token exchange. Sign in "
        + "to the MCP server again. If the person's Storyteller account was removed, register again with sform or the "
        + "admin UI; otherwise an administrator checks the person's account and the API's Auth:TokenExchange settings.";

    // The API's ErrorCode for what it refuses to the actor the token acts through (NoSecretReveal): a secret read,
    // giving out credentials that read secrets (creating or resetting a machine with a Secrets scope, or replacing its
    // federation rules), and giving the secrets of a project to more machines (SecretDeliveryKinds of the key/value policy,
    // or enabling a credential kind whose machines would then get them).
    public const string ActorRestrictedCode = "ActorRestricted";

    public const string ActorRestrictedMessage =
        "The Storyteller API refuses this to the assistant: it acts through the MCP server, whose actor may not reveal "
        + "secrets (NoSecretReveal). The API withholds secret values from it and gives out no credentials that read them "
        + "(creating or resetting a machine with a Secrets scope, replacing its federation rules), and it does not let it "
        + "give the secrets of a project to more machines (secretDeliveryKinds of the key/value policy, or enabling a "
        + "credential kind). Only the person can do this, in the admin UI or with sform: tell them what you wanted to do "
        + "and why, and do not do it for them.";

    // The API's ErrorCode for every change through a client app that may only read (the actor's ReadOnly restriction for
    // a client app the API does not trust): no role and no new sign-in lifts it.
    public const string ActorReadOnlyCode = "ActorReadOnly";

    public const string ActorReadOnlyMessage =
        "The 2S API lets this client app only read for you, so the change was not made. Make it in the admin UI or with "
        + "sform, or ask the operator of the deployment to trust this app.";

    // The API's ErrorCode for what needs a recent sign-in of the person (Auth:StepUp, RFC 9470): a 401 with the window in
    // Details.MaxAge and in the WWW-Authenticate challenge.
    public const string StepUpRequiredCode = Sdk.StepUp.ErrorCode;

    // The MCP client signs the person in at the identity provider itself and cannot ask it for a new sign-in (max_age); a
    // token exchange copies the old time of the sign-in. The admin UI's Sign out ends the AuthKit session only while the
    // admin UI has a session of its own, so the person signs in there first.
    public const string SignOutFirst =
        "A reconnect that reuses the person's browser session keeps the old sign-in: ask the person to sign out at the "
        + "identity provider first (for AuthKit, open the admin UI in that browser, sign in if it asks, then use its Sign "
        + "out), then reconnect the MCP server in the client";

    public const string StepUpRemedy =
        SignOutFirst + " and retry, or to make the change in the admin UI. The assistant cannot do this itself.";

    // A restore or a purge answers 200 and refuses each secret it may not touch for a stale sign-in with this code. A
    // prefix selects the keys that match when each request runs, so the retry names the refused keys, never the prefix:
    // a purge by the prefix again could remove for good a key deleted meanwhile.
    public const string StepUpItemsNotice =
        "The items with ErrorCode StepUpRequired were refused because the person's sign-in is not recent: the Storyteller "
        + "API needs a recent sign-in of the person for secret values. " + SignOutFirst + ", and retry only those items: "
        + "pass their keys in 'keys' (at most 100 per call), not the original 'keyPrefix'. Or make the change in the admin "
        + "UI. The assistant cannot do the sign-in itself.";

    // The text of a step-up, with the window written out when the API names it ("within the last 10 minutes").
    public static string StepUpRequiredMessage(TimeSpan? maxAge)
    {
        var window = maxAge is { } value && value > TimeSpan.Zero ? $" (within the last {DescribeWindow(value)})" : string.Empty;

        return $"The Storyteller API needs a recent sign-in of the person for this{window}: reading or writing secret values, "
            + "creating or resetting machine credentials, changing federation rules. " + StepUpRemedy;
    }

    // "10 minutes", "1 hour", "90 seconds": the largest unit that divides the window, as the API writes it.
    public static string DescribeWindow(TimeSpan duration)
    {
        return Sdk.StepUp.DescribeWindow(duration);
    }

    public static CallToolResult ToResult(Sdk.ApiException exception)
    {
        var (errorCode, message, hint, errors) = Read(exception);
        var status = exception.StatusCode;
        long? maxAgeSeconds = null;

        // First: the API answers the actor's refusal of a read before the step-up, so a step-up is never an actor's.
        if (Sdk.StepUp.IsStepUpRequired(exception, out var maxAge))
        {
            errorCode = StepUpRequiredCode;
            message = StepUpRequiredMessage(maxAge);
            hint = null;
            errors = null;
            maxAgeSeconds = maxAge is { } window ? (long)Math.Floor(window.TotalSeconds) : null;
        }
        else if (string.Equals(errorCode, ActorRestrictedCode, StringComparison.Ordinal))
        {
            message = ActorRestrictedMessage;
            hint = null;
        }
        else if (string.Equals(errorCode, ActorReadOnlyCode, StringComparison.Ordinal))
        {
            message = ActorReadOnlyMessage;
            hint = null;
        }
        else if (status == 422)
        {
            message = BindingMessage;
            hint = null;
            errors = null;
        }
        else if (status >= 500)
        {
            message = ServerMessage;
            hint = null;
            errors = null;
        }
        else if (string.IsNullOrWhiteSpace(message))
        {
            message = DefaultMessage(status);
        }

        var details = new JObject { ["Status"] = status };

        if (!string.IsNullOrEmpty(errorCode))
        {
            details["ErrorCode"] = errorCode;
        }

        // Structured Message is the API's (or the fixed) message alone; the text below composes it with status and hint.
        details["Message"] = message;

        if (!string.IsNullOrEmpty(hint))
        {
            details["Hint"] = hint;
        }

        if (errors is not null)
        {
            details["Errors"] = errors;
        }

        if (maxAgeSeconds is { } seconds)
        {
            details["MaxAge"] = seconds;
        }

        var text = $"Storyteller API answered {status}{(string.IsNullOrEmpty(errorCode) ? string.Empty : " " + errorCode)}: {message}"
            + (string.IsNullOrEmpty(hint) ? string.Empty : $" Hint: {hint}");

        return ToolResults.Error(text, details);
    }

    // The code for a log or a check: the step-up's known code, or the code of a body the client read.
    public static string? GetErrorCode(Sdk.ApiException exception)
    {
        return Sdk.StepUp.IsStepUpRequired(exception) ? StepUpRequiredCode : Read(exception).ErrorCode;
    }

    private static (string? ErrorCode, string? Message, string? Hint, JArray? Errors) Read(Sdk.ApiException exception)
    {
        return exception switch
        {
            Sdk.ApiException<Sdk.SchemaValidationErrorResponse> { Result: { } result } => (
                result.ErrorCode,
                result.Message,
                result.Hint,
                result.Errors is null ? null : new JArray(result.Errors.Select(error => new JObject
                {
                    ["AnnotationKey"] = error.AnnotationKey,
                    ["ViewName"] = error.ViewName,
                    ["Errors"] = new JArray(error.Errors ?? []),
                }))),
            Sdk.ApiException<Sdk.ErrorResponse> { Result: { } result } => (result.ErrorCode, result.Message, result.Hint, null),
            { StatusCode: 400 } => ReadBadRequestBody(exception),
            _ => (null, null, null, null),
        };
    }

    // A 400 the document of the operation does not describe, so the client kept its body as text: every route answers
    // 400 InvalidName for an organization, project or view that is no name (424-241). Only the ErrorResponse's ErrorCode,
    // Message and Hint are read, as from a typed body; never its Error or Details.
    private static (string? ErrorCode, string? Message, string? Hint, JArray? Errors) ReadBadRequestBody(Sdk.ApiException exception)
    {
        if (string.IsNullOrWhiteSpace(exception.Response) || !exception.Response.TrimStart().StartsWith('{'))
        {
            return (null, null, null, null);
        }

        try
        {
            var body = JObject.Parse(exception.Response);
            return (Text(body, "ErrorCode"), Text(body, "Message"), Text(body, "Hint"), null);
        }
        catch (JsonReaderException)
        {
            return (null, null, null, null);
        }

        static string? Text(JObject body, string name)
        {
            return body.TryGetValue(name, StringComparison.Ordinal, out var value) && value.Type == JTokenType.String ? value.Value<string>() : null;
        }
    }

    private static string DefaultMessage(int status)
    {
        return status switch
        {
            400 => "The API refused the request as invalid.",
            401 => UnauthorizedMessage,
            403 => "The signed-in person has no access to this operation; a higher role on the project is needed.",
            404 => "It does not exist, or it is not visible to the signed-in person.",
            409 => "It conflicts with the current state; read it again and retry.",
            412 => "A precondition failed: it changed since it was read.",
            413 => "The request is too large.",
            _ => "The API refused the request.",
        };
    }
}
