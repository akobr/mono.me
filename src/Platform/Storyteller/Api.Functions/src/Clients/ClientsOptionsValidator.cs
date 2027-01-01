using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Clients;

// The internal endpoint publishes these settings, so each rule takes only the public kind of a value: a DSN without its
// secret part, a project token and never a personal API key, a host without user info, a switch that is true or false. The
// messages name the setting and never its value, which may be the secret that was refused.
public sealed class ClientsOptionsValidator : IValidateOptions<ClientsOptions>
{
    private const string ProjectTokenPrefix = "phc_";

    public ValidateOptionsResult Validate(string? name, ClientsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        Validate(nameof(ClientsOptions.Sform), options.Sform, failures);
        Validate(nameof(ClientsOptions.AdminUi), options.AdminUi, failures);

        if (!IsBlankOr(options.AdminUi?.ShowNotOffered, value => bool.TryParse(value, out _)))
        {
            failures.Add($"{ClientsOptions.SectionName}:{nameof(ClientsOptions.AdminUi)}:{nameof(AdminUiClientOptions.ShowNotOffered)} must be empty, true or false.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Validate(string client, ClientOptions? options, List<string> failures)
    {
        if (options is null)
        {
            return;
        }

        var section = $"{ClientsOptions.SectionName}:{client}";

        if (!IsBlankOr(options.SentryDsn, IsPublicDsn))
        {
            failures.Add($"{section}:{nameof(ClientOptions.SentryDsn)} must be empty or a DSN with its public key only: https://<key>@<host>/<project>.");
        }

        if (!IsBlankOr(options.PostHogProjectToken, IsProjectToken))
        {
            failures.Add($"{section}:{nameof(ClientOptions.PostHogProjectToken)} must be empty or the token of a project ({ProjectTokenPrefix}…), never a personal API key.");
        }

        if (!IsBlankOr(options.PostHogHost, IsHost))
        {
            failures.Add($"{section}:{nameof(ClientOptions.PostHogHost)} must be empty or an absolute https URL without user info, a query or a fragment.");
        }
    }

    private static bool IsBlankOr(string? value, Func<string, bool> isValid)
    {
        return string.IsNullOrWhiteSpace(value) || isValid(value);
    }

    // An older DSN has a secret after the key (https://<key>:<secret>@…).
    private static bool IsPublicDsn(string value)
    {
        return TryGetHttps(value, out var uri)
            && uri.UserInfo.Length > 0
            && !uri.UserInfo.Contains(':', StringComparison.Ordinal)
            && uri.AbsolutePath.Length > 1;
    }

    private static bool IsProjectToken(string value)
    {
        return value.Length > ProjectTokenPrefix.Length
            && value.StartsWith(ProjectTokenPrefix, StringComparison.Ordinal)
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
    }

    private static bool IsHost(string value)
    {
        return TryGetHttps(value, out var uri) && uri.UserInfo.Length == 0;
    }

    // As written: the clients take the value as it is, so white space around it is refused.
    private static bool TryGetHttps(string value, out Uri uri)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out uri!)
            && value.Trim().Length == value.Length
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0;
    }
}
