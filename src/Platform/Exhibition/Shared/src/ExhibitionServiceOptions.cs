namespace _42.Platform.Exhibition.Shared;

// What a service says about itself in code. The rest comes from the configuration: ExhibitionCorsOptions and
// ExhibitionRateLimitOptions.
public sealed class ExhibitionServiceOptions
{
    // The short name of the service: cad, crm, hr, social or director. It is the app of the answer of GET /.
    public string ServiceName { get; set; } = string.Empty;

    // Whether a browser of another origin may send the Authorization header. The Director only: the applications take
    // no token, so their preflight refuses a request that carries one.
    public bool AllowAuthorizationHeader { get; set; }
}
