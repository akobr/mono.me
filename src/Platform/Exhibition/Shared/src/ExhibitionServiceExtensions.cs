using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace _42.Platform.Exhibition.Shared;

// What every service of the exhibition has, the Director too: the service defaults, the client's address behind the
// ingress, CORS for the SPA, a rate limit per address, errors as problems and one JSON.
public static class ExhibitionServiceExtensions
{
    private const string PipelineKey = "42.Platform.Exhibition.Shared.Pipeline";

    // The switch of ASP.NET Core's own forwarded headers middleware (ASPNETCORE_FORWARDEDHEADERS_ENABLED).
    private const string HostForwardedHeadersKey = "ForwardedHeaders_Enabled";

    // How long a browser keeps the answer of a preflight, so that a page that polls asks once.
    private static readonly TimeSpan PreflightMaxAge = TimeSpan.FromHours(1);

    // A second call only configures the options: the service defaults must be added once (they add a resilience handler
    // to every HttpClient and a health check by name).
    public static WebApplicationBuilder AddExhibitionService(this WebApplicationBuilder builder, Action<ExhibitionServiceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;
        services.AddOptions<ExhibitionServiceOptions>();

        if (configure is not null)
        {
            services.Configure(configure);
        }

        if (services.Any(service => service.ImplementationType == typeof(ExhibitionCorsOptionsValidator)))
        {
            return builder;
        }

        // No HTTP logging and no capture of headers, here or in the defaults: the Director's requests carry a
        // visitor's token.
        builder.AddServiceDefaults();

        services.AddOptions<ExhibitionCorsOptions>().Bind(builder.Configuration.GetSection(ExhibitionCorsOptions.SectionName)).ValidateOnStart();
        services.AddOptions<ExhibitionRateLimitOptions>().Bind(builder.Configuration.GetSection(ExhibitionRateLimitOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ExhibitionCorsOptions>, ExhibitionCorsOptionsValidator>();
        services.AddSingleton<IValidateOptions<ExhibitionRateLimitOptions>, ExhibitionRateLimitOptionsValidator>();

        services.TryAddSingleton(TimeProvider.System);

        services.ConfigureHttpJsonOptions(json => ExhibitionJson.Apply(json.SerializerOptions));

        // A body that cannot be read is a bare 400, which the status handler turns into a problem. In Development
        // minimal APIs would throw instead, and a caller's typo would be an error in the log.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

        // A service is reached only through the Container Apps ingress, which appends the address it saw to
        // X-Forwarded-For. So the last entry is the client, whatever the client wrote before it. ASP.NET Core takes the
        // header only from a known proxy, by default the loopback; the ingress is none, so the lists are cleared.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
        });

        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<ExhibitionCorsOptions>, IOptions<ExhibitionServiceOptions>>(
            (cors, settings, service) => cors.AddDefaultPolicy(policy => ConfigureCors(policy, settings.Value, service.Value)));

        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<ExhibitionRateLimitOptions>>(
            (limiter, limits) => ExhibitionRateLimiter.Configure(limiter, limits.Value));

        return builder;
    }

    // The order is the contract. The forwarded headers come first, so everything after them sees the client's address.
    // CORS comes before the limiter, so a preflight is answered without being counted and a 429 carries the CORS
    // headers. The endpoints and a service's own middleware come last.
    //
    // The two error handlers stand outside CORS and write only a body: CORS adds its headers when a response starts,
    // whoever writes it. The routing is placed here, before CORS and the limiter, which both look at the endpoint (an
    // endpoint opts out of the limit by its metadata).
    //
    // A service that uses the authentication or authorization middleware calls UseAuthentication and UseAuthorization
    // itself, after this method: otherwise ASP.NET Core places them in front of everything here, the routing included.
    public static WebApplication UseExhibitionService(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // A second call would count every request twice.
        if (!((IApplicationBuilder)app).Properties.TryAdd(PipelineKey, true))
        {
            return app;
        }

        // With its switch on, ASP.NET Core has taken the last entry already, by the same options. A second pass would
        // take the entry before it, which the client wrote.
        if (!string.Equals(app.Configuration[HostForwardedHeadersKey], "true", StringComparison.OrdinalIgnoreCase))
        {
            app.UseForwardedHeaders();
        }

        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = ExhibitionErrors.HandleExceptionAsync,

            // A request that the server refused to read is the caller's doing, and anyone can send one as often as
            // the rate limit allows. It gets its status and no line of the log, which has a daily cap. Every other
            // exception is logged.
            SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException,
        });
        app.UseStatusCodePages(ExhibitionErrors.HandleStatusCodeAsync);

        app.UseRouting();
        app.UseCors();
        app.UseRateLimiter();

        app.MapDefaultEndpoints();

        return app;
    }

    // GET /: { "app", "solution", "version" }. Without a name it is the service name of the options.
    //
    // The route is outside the rate limit. The SPA wakes a sleeping service with it, and a 429 would tell it nothing
    // about whether the service is up. It costs no more than the 429 would: no read of the platform, a fixed answer.
    public static RouteHandlerBuilder MapExhibitionRoot(this IEndpointRouteBuilder endpoints, string? appName = null, string? solution = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var services = endpoints.ServiceProvider;
        var environment = services.GetRequiredService<IHostEnvironment>();

        if (string.IsNullOrWhiteSpace(appName))
        {
            appName = services.GetRequiredService<IOptions<ExhibitionServiceOptions>>().Value.ServiceName;
        }

        if (string.IsNullOrWhiteSpace(appName))
        {
            appName = environment.ApplicationName;
        }

        var info = ServiceInfo.Of(appName, solution, environment);

        return endpoints.MapGet("/", () => TypedResults.Ok(info)).DisableRateLimiting();
    }

    // No credentials: the Director's token travels in a header, and no service sets a cookie.
    private static void ConfigureCors(CorsPolicyBuilder policy, ExhibitionCorsOptions settings, ExhibitionServiceOptions service)
    {
        string[] headers = service.AllowAuthorizationHeader
            ? [HeaderNames.ContentType, ExhibitionHeaders.Session, HeaderNames.Authorization]
            : [HeaderNames.ContentType, ExhibitionHeaders.Session];

        policy
            .WithOrigins([.. settings.GetOrigins()])
            .WithMethods(HttpMethods.Get, HttpMethods.Post)
            .WithHeaders(headers)
            .WithExposedHeaders(HeaderNames.RetryAfter)
            .SetPreflightMaxAge(PreflightMaxAge);
    }
}
