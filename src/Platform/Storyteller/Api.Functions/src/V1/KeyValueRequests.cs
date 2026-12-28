using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Azure.Functions.Worker.Http;

namespace _42.Platform.Storyteller.Api.V1;

// The authorization rules shared by the key/value endpoints (spec section 24).
internal static class KeyValueAuthorization
{
    // What a machine is told that calls an Administrator operation; the functions name it in [UserOnly] too.
    public const string AdministratorNeeded = "Only a user with the Administrator role may call this operation; machines cannot.";

    // Administrators only, and never a machine: the policy, purges, permanent deletes, the audit trail and usage.
    public static async Task CheckAdministratorAsync(HttpRequestData request, IAccessService access, string organization, string project)
    {
        request.EnsureUser(AdministratorNeeded);
        await request.CheckUserAccessToProjectAsync(access, organization, project, AccountRole.Administrator);
    }

    // An explicit request for secret values (a reveal, an export with secrets) by a caller without the read rights.
    public static void EnsureSecretReadRights(SecretRights rights)
    {
        if (rights.CanReadSecrets)
        {
            return;
        }

        throw Refused(rights, isRead: true);
    }

    // A write that is all about secrets (protect) by a caller without the write rights; the service checks the same bit.
    public static void EnsureSecretWriteRights(SecretRights rights)
    {
        if (rights.CanWriteSecrets)
        {
            return;
        }

        throw Refused(rights, isRead: false);
    }

    // A read the service may refuse for a secret it would reveal (a reveal, the diff of a secret's text): under the
    // actor's NoSecretReveal, the step-up and the machines the project limits its secrets to.
    public static Task<T> UnderSecretReadRuleAsync<T>(SecretRights rights, Func<Task<T>> action)
    {
        return UnderSecretRuleAsync(rights, isRead: true, action);
    }

    // A write the service may refuse for a secret key or item (set, delete, import): under a write consent, which covers no
    // secret, the step-up and the machines the project limits its secrets to.
    public static Task<T> UnderSecretWriteRuleAsync<T>(SecretRights rights, Func<Task<T>> action)
    {
        return UnderSecretRuleAsync(rights, isRead: false, action);
    }

    // A bulk operation (restore, purge) answers a secret it refused per item, Forbidden with AccessDenied. When the write
    // right was withheld only by the step-up, those items say so (StepUpRequired), so the client knows a new sign-in helps.
    public static KeyValueBulkResult WithStepUpOutcomes(SecretRights rights, KeyValueBulkResult result)
    {
        if (!rights.IsWriteWithheldByStepUp)
        {
            return result;
        }

        var refusal = new StepUpRequiredException(rights.StepUpMaxAge);
        return result with
        {
            Items = result.Items
                .Select(item => item is { Outcome: KeyValueBulkOutcome.Forbidden, ErrorCode: ErrorCodes.AccessDenied }
                    ? item with { ErrorCode = refusal.ErrorCode, Message = refusal.Message }
                    : item)
                .ToList(),
        };
    }

    // An import refuses a secret item per item when the key became a secret after its plan (the single write of a
    // conflicting batch, a delete of Replace): AccessDenied, which says StepUpRequired as above when the step-up withheld
    // the right. The items written before stay written.
    public static KeyValueImportResult WithStepUpOutcomes(SecretRights rights, KeyValueImportResult result)
    {
        if (!rights.IsWriteWithheldByStepUp)
        {
            return result;
        }

        var refusal = new StepUpRequiredException(rights.StepUpMaxAge);
        return result with
        {
            Items = result.Items
                .Select(item => item.ErrorCode == ErrorCodes.AccessDenied
                    ? item with { ErrorCode = refusal.ErrorCode, Message = refusal.Message }
                    : item)
                .ToList(),
        };
    }

    // The service refuses a secret with AccessDenied; when the only reason is the actor, the step-up or that the project
    // gives its secrets to other machines, the client learns that. Only the right of the direction counts: a machine
    // without it would not get it with other credentials either.
    private static async Task<T> UnderSecretRuleAsync<T>(SecretRights rights, bool isRead, Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (AccessDeniedException exception) when (IsWithheld(rights, isRead) && exception.ErrorCode == ErrorCodes.AccessDenied)
        {
            throw Refused(rights, isRead);
        }
    }

    // Whether the right of the direction was withheld from a caller that has it: by the actor, by the step-up or because
    // the project gives its secrets to other machines.
    private static bool IsWithheld(SecretRights rights, bool isRead)
    {
        return isRead
            ? rights.IsReadWithheldByActor || rights.IsReadWithheldByStepUp || rights.IsReadWithheldByDelivery
            : rights.IsWriteWithheldByActor || rights.IsWriteWithheldByStepUp || rights.IsWriteWithheldByDelivery;
    }

    // When the right was withheld only by the actor, the step-up or the machines the project chose, the client learns that:
    // the actor first (a new sign-in does not lift it), then the step-up (401, a new sign-in helps). A user is never
    // withheld by the choice of machines and a machine never by the actor or the step-up.
    private static StorytellerException Refused(SecretRights rights, bool isRead)
    {
        if (isRead ? rights.IsReadWithheldByActor : rights.IsWriteWithheldByActor)
        {
            return isRead ? KeyValueErrors.ActorRestricted() : WriteConsentLimits.NotEnough("it writes a secret.");
        }

        if (isRead ? rights.IsReadWithheldByStepUp : rights.IsWriteWithheldByStepUp)
        {
            return new StepUpRequiredException(rights.StepUpMaxAge);
        }

        return (isRead ? rights.IsReadWithheldByDelivery : rights.IsWriteWithheldByDelivery)
            ? KeyValueErrors.SecretDeliveryRefused(rights.DeliveryKinds)
            : new AccessDeniedException("The caller has no rights to the secrets of the project.");
    }
}

// Query parameters of the key/value endpoints; a value that does not parse is 400 InvalidQuery.
internal static class KeyValueQuery
{
    public static bool GetBool(HttpRequestData request, string name)
    {
        var raw = request.Query[name];

        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        return bool.TryParse(raw, out var value)
            ? value
            : throw Invalid(name, "true or false");
    }

    public static ulong? GetVersion(HttpRequestData request, string name)
    {
        var raw = request.Query[name];

        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        return ulong.TryParse(raw, out var value)
            ? value
            : throw Invalid(name, "a version number");
    }

    public static TEnum? GetEnum<TEnum>(HttpRequestData request, string name)
        where TEnum : struct, Enum
    {
        var raw = request.Query[name];
        return string.IsNullOrEmpty(raw) ? null : ParseEnum<TEnum>(name, raw);
    }

    // Repeatable (?protection=Public&protection=Standard) or comma-separated.
    public static IReadOnlyCollection<KeyValueProtection>? GetProtections(HttpRequestData request)
    {
        var values = request.Query.GetValues(Definitions.Parameters.Protection);

        if (values is null || values.Length == 0)
        {
            return null;
        }

        var protections = values
            .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(value => ParseEnum<KeyValueProtection>(Definitions.Parameters.Protection, value))
            .Distinct()
            .ToList();

        return protections.Count == 0 ? null : protections;
    }

    public static DateTimeOffset? GetTime(HttpRequestData request, string name)
    {
        var raw = request.Query[name];

        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(raw, null, System.Globalization.DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : throw Invalid(name, "an ISO 8601 date or time");
    }

    public static DateOnly? GetDate(HttpRequestData request, string name)
    {
        var raw = request.Query[name];

        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        if (DateOnly.TryParseExact(raw, "yyyy-MM-dd", out var date))
        {
            return date;
        }

        return DateTimeOffset.TryParse(raw, null, System.Globalization.DateTimeStyles.AssumeUniversal, out var time)
            ? DateOnly.FromDateTime(time.UtcDateTime)
            : throw Invalid(name, "a date (yyyy-MM-dd)");
    }

    // One name or number: Enum.TryParse would combine "A,B" into the value of A | B, which can be another defined value.
    private static TEnum ParseEnum<TEnum>(string name, string raw)
        where TEnum : struct, Enum
    {
        return !raw.Contains(',', StringComparison.Ordinal)
            && Enum.TryParse<TEnum>(raw, ignoreCase: true, out var value) && Enum.IsDefined(value)
            ? value
            : throw Invalid(name, string.Join(", ", Enum.GetNames<TEnum>()));
    }

    private static InvalidInputException Invalid(string name, string expected)
    {
        return new InvalidInputException($"The query parameter '{name}' must be {expected}.", ErrorCodes.InvalidQuery);
    }
}
