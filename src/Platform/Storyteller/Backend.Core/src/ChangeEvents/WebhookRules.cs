using System.Security.Cryptography;
using System.Text;
using _42.Platform.Storyteller.Accessing.Federation;

namespace _42.Platform.Storyteller.ChangeEvents;

// The rules of a webhook's settings (spec 424-49, section 8.3). Pure: each check throws the 400 of its rule, so the API can
// refuse a request before it asks for a new sign-in, and the service checks the same again before it writes. A message
// never repeats the URL, which is often a credential itself.
public static class WebhookRules
{
    public const int MaxUrlLength = 2_048;
    public const int MaxDescriptionLength = 256;
    public const int MaxViews = 100;
    public const int MaxTypes = 20;

    // A view name in a webhook's Views: the cursor's id (whc.{32 hex digits}.{view}) must fit the 255 characters of a
    // Cosmos DB id.
    public const int MaxViewNameLength = 200;

    // The settings of a new webhook, normalized: a trimmed URL and description, the views and types once each.
    public static WebhookSettings Validate(WebhookCreate create, bool allowPrivateNetworks)
    {
        ArgumentNullException.ThrowIfNull(create);

        return new WebhookSettings(
            ValidateUrl(create.Url, allowPrivateNetworks),
            ValidateDescription(create.Description),
            ValidateViews(create.Views),
            ValidateTypes(create.Types),
            create.IncludeActor,
            create.Enabled);
    }

    // As Validate, with a null URL when the update keeps the current one.
    public static WebhookSettings Validate(WebhookUpdate update, bool allowPrivateNetworks)
    {
        ArgumentNullException.ThrowIfNull(update);

        return new WebhookSettings(
            update.Url is null ? null : ValidateUrl(update.Url, allowPrivateNetworks),
            ValidateDescription(update.Description),
            ValidateViews(update.Views),
            ValidateTypes(update.Types),
            update.IncludeActor,
            update.Enabled);
    }

    // The URL trimmed: absolute https on port 443 with a DNS host, no user information and no fragment, a query allowed
    // (FederationValidation.ValidateMetadataUrl); private networks lift https, the port and the DNS host, for local work.
    public static string ValidateUrl(string? url, bool allowPrivateNetworks)
    {
        var trimmed = url?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            throw new InvalidInputException("The URL of a webhook is required.", ErrorCodes.InvalidWebhookUrl);
        }

        if (FindUrlProblem(trimmed, allowPrivateNetworks) is { } reason)
        {
            throw new InvalidInputException($"The URL of the webhook is not valid: {reason}", ErrorCodes.InvalidWebhookUrl);
        }

        return trimmed;
    }

    // Why a URL breaks the rules of ValidateUrl, in words that never repeat it; null when it keeps them. The delivery checks
    // a stored URL again with it, as the rules may be stricter now than when it was stored.
    public static string? FindUrlProblem(string? url, bool allowPrivateNetworks)
    {
        if (url is { Length: > MaxUrlLength })
        {
            return $"it is longer than {MaxUrlLength:N0} characters.";
        }

        return FederationValidation.ValidateMetadataUrl(url, allowPrivateNetworks, allowQuery: true);
    }

    // The first 16 hexadecimal characters of the SHA-256 of the URL: tells two URLs apart without showing either.
    public static string GetFingerprint(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16];
    }

    // The host of a valid URL (in lower case, in ASCII by the rules, an IPv6 address in brackets), which logs may name.
    public static string GetHost(string url)
    {
        return new Uri(url, UriKind.Absolute).Host;
    }

    // What the API shows of a valid URL: its scheme, host and a port other than the scheme's, as https://host/….
    public static string GetEndpoint(string url)
    {
        var uri = new Uri(url, UriKind.Absolute);
        var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
        return $"{uri.Scheme}://{uri.Host}{port}/…";
    }

    // A name a view can have: one by NameRules, or one of a view created before that rule, which keeps working (the
    // watch, the log and the deliveries take any view of a route). Only what no view of a route can hold and the cursor's
    // id cannot take is refused: a blank name, '/', '\', '?', '#', a control character, more than MaxViewNameLength.
    public static bool IsValidViewName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name)
               && name.Length <= MaxViewNameLength
               && name.Trim().Length == name.Length
               && !name.Any(character => character is '/' or '\\' or '?' or '#' || char.IsControl(character));
    }

    private static string? ValidateDescription(string? description)
    {
        var trimmed = description?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > MaxDescriptionLength)
        {
            throw new InvalidInputException($"The description of a webhook has at most {MaxDescriptionLength} characters.", ErrorCodes.InvalidWebhook);
        }

        return trimmed;
    }

    // Names of views (a view that does not exist yet may be named, IsValidViewName); none for every view.
    private static IReadOnlyList<string> ValidateViews(IReadOnlyList<string>? views)
    {
        if (views is null || views.Count == 0)
        {
            return [];
        }

        var result = new List<string>(views.Count);

        foreach (var view in views)
        {
            var name = view?.Trim();

            if (!IsValidViewName(name))
            {
                throw new InvalidInputException(
                    $"The view name '{name}' of the webhook is not valid: name a view of the project, with at most {MaxViewNameLength} characters and none of '/', '\\', '?' and '#'.",
                    ErrorCodes.InvalidName);
            }

            if (!result.Contains(name!, StringComparer.Ordinal))
            {
                result.Add(name!);
            }
        }

        if (result.Count > MaxViews)
        {
            throw new InvalidInputException($"A webhook names at most {MaxViews} views; none means every view.", ErrorCodes.InvalidWebhook);
        }

        return result;
    }

    // Kinds or short types as the watch takes them (ChangeEventTypeFilter), in lower case, once each; none for every type.
    private static IReadOnlyList<string> ValidateTypes(IReadOnlyList<string>? types)
    {
        if (types is null || types.Count == 0)
        {
            return [];
        }

        if (types.Any(type => type is null))
        {
            throw new InvalidInputException("A type of the webhook is null.", ErrorCodes.InvalidEventType);
        }

        if (!ChangeEventTypeFilter.TryParse(types, out _, out var invalidValue))
        {
            throw new InvalidInputException(
                $"The type '{invalidValue}' of the webhook is unknown. Use the kinds {ChangeEventTypes.AnnotationKind}, {ChangeEventTypes.ConfigurationKind} and {ChangeEventTypes.KeyValueKind}, or short types such as {ChangeEventTypes.ConfigurationChanged}.",
                ErrorCodes.InvalidEventType);
        }

        var result = types
            .Select(type => type.Trim().ToLowerInvariant())
            .Where(type => type.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (result.Count > MaxTypes)
        {
            throw new InvalidInputException($"A webhook names at most {MaxTypes} types; none means every type.", ErrorCodes.InvalidWebhook);
        }

        return result;
    }
}
