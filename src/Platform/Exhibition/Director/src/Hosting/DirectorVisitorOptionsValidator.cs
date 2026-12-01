using _42.Platform.Storyteller.Sdk.Credentials;

using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Director.Hosting;

// Outside Development the Director starts only when it can check a token: an issuer, a key source and an audience.
// The open mode, where everybody is one visitor, is for a developer's machine: never outside Development, and never
// on a host that looks like a deployment, whatever its environment says.
internal sealed class DirectorVisitorOptionsValidator : IValidateOptions<DirectorVisitorOptions>
{
    // Set by Azure Container Apps, Kubernetes and Azure App Service on their hosts.
    private static readonly string[] HostVariables = ["CONTAINER_APP_NAME", "KUBERNETES_SERVICE_HOST", "WEBSITE_SITE_NAME"];

    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;

    public DirectorVisitorOptionsValidator(IHostEnvironment environment, IConfiguration configuration)
    {
        _environment = environment;
        _configuration = configuration;
    }

    public ValidateOptionsResult Validate(string? name, DirectorVisitorOptions options)
    {
        var failures = new List<string>();

        if (options.Mode == VisitorMode.Open)
        {
            CheckOpenMode(failures);
        }
        else
        {
            CheckTokens(options, failures);
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    // The keys and the issuer never cross a network in clear text, by the rule of the platform's own URLs.
    private static bool IsAllowedUrl(string value)
    {
        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && StorytellerUrlRule.IsAllowed(uri);
    }

    private void CheckOpenMode(List<string> failures)
    {
        const string setting = $"{DirectorVisitorOptions.SectionName}:{nameof(DirectorVisitorOptions.Mode)}";

        if (!_environment.IsDevelopment())
        {
            failures.Add($"{setting} is {nameof(VisitorMode.Open)}, which lets everybody start a run. It is for the Development environment only.");
        }

        var host = HostVariables.FirstOrDefault(IsSet);

        if (host is not null)
        {
            failures.Add($"{setting} is {nameof(VisitorMode.Open)} on a host that sets {host}. The open mode never runs on a deployed host.");
        }
    }

    private void CheckTokens(DirectorVisitorOptions options, List<string> failures)
    {
        const string section = DirectorVisitorOptions.SectionName;

        if (options.Audiences.Any(string.IsNullOrWhiteSpace))
        {
            // a setting left empty (Director__Visitors__Audiences__1=) could hide a missing audience
            failures.Add($"{section}:{nameof(options.Audiences)} entries must not be blank.");
        }

        if (!string.IsNullOrWhiteSpace(options.Issuer) && !IsAllowedUrl(options.Issuer))
        {
            failures.Add($"{section}:{nameof(options.Issuer)} must be an absolute https URL.");
        }

        var jwksUri = options.GetJwksUri();

        if (jwksUri.Length > 0 && !IsAllowedUrl(jwksUri))
        {
            failures.Add($"{section}:{nameof(options.JwksUri)} must be an absolute https URL; http is allowed only for localhost or a loopback address.");
        }

        if (_environment.IsDevelopment())
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add($"{section}:{nameof(options.Issuer)} is required: the Director accepts a run only with a token of that issuer.");
        }

        if (jwksUri.Length == 0)
        {
            failures.Add($"{section}:{nameof(options.JwksUri)} or {section}:{nameof(options.ClientId)} is required: the keys that sign the tokens.");
        }

        if (options.GetAudiences().Count == 0)
        {
            failures.Add($"{section}:{nameof(options.Audiences)} needs at least one audience: every WorkOS application of the environment has the same issuer.");
        }
    }

    // The configuration holds the environment; the environment itself is asked too, so no other source can hide it.
    private bool IsSet(string variable)
    {
        return !string.IsNullOrWhiteSpace(_configuration[variable]) || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable));
    }
}
