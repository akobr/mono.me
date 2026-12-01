namespace _42.Platform.Exhibition.Shared;

// Section Exhibition:Cors: the browser origins that may call the service, which is the SPA's. None means no
// cross-origin access at all: a browser then lets only a page of the service's own origin read an answer.
public sealed class ExhibitionCorsOptions
{
    public const string SectionName = "Exhibition:Cors";

    // Origins as a browser sends them: scheme, host and port, no path. For example https://exhibition.2s.42for.net.
    public IList<string> AllowedOrigins { get; set; } = [];

    // The origins to compare with. An empty entry is skipped (a deployment writes one for a value it does not have
    // yet), and a trailing slash is dropped: a browser never sends one, so the entry would match nothing.
    public IReadOnlyList<string> GetOrigins()
    {
        return AllowedOrigins
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim().TrimEnd('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
