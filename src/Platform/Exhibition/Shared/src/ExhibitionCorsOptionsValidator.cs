using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Shared;

// An entry that is not an origin would match no browser, and the SPA would fail with a CORS error that names nothing.
// So the service refuses to start with one. The wildcard is refused too: the list is the only way in.
public sealed class ExhibitionCorsOptionsValidator : IValidateOptions<ExhibitionCorsOptions>
{
    private const string Expected = "Write the scheme, the host and the port, without a path, such as https://exhibition.2s.42for.net.";

    public ValidateOptionsResult Validate(string? name, ExhibitionCorsOptions options)
    {
        var failures = options.GetOrigins()
            .Where(origin => !IsOrigin(origin))
            .Select(origin => $"{ExhibitionCorsOptions.SectionName}:AllowedOrigins '{origin}' is not an origin. {Expected}")
            .ToList();

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // A browser leaves the default port out of the Origin header, so an entry with one is refused as well.
    private static bool IsOrigin(string origin)
    {
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase);
    }
}
