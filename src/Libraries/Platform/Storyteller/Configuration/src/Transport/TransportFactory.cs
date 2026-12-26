using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Sdk.Configuring.Settings;
using _42.Platform.Storyteller.Sdk.Credentials;
using _42.Platform.Storyteller.Sdk.Resilience;
using Microsoft.Extensions.Http.Resilience;

namespace _42.Platform.Storyteller.Sdk.Configuring.Transport;

// The transport of the provider, of the document service and of Hosting's catalog, built by hand: the provider runs
// before the container exists, and a client of AddStorytellerSdk would collide with the application's own
// ISdkConfiguration and get a second resilience handler from Aspire's service defaults.
//
//   StorytellerCredentialHandler        Authorization, one renewal on a 401
//     └─ ResilienceHandler              retries of GET, circuit breaker, attempt timeout
//          └─ RetryAfterHandler         notes a Retry-After for the polls
//               └─ SocketsHttpHandler   client certificate, no redirects
internal static class TransportFactory
{
    // A host without TLS (a local Functions host) reads the certificate from this header, as sform sends it.
    internal const string LocalCertificateHeaderName = "X-ARR-ClientCert";

    private static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(5);

    // The configurations client over a client of its own.
    public static StorytellerTransport Create(StorytellerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var httpClient = CreateHttpClient(settings);
        return new StorytellerTransport(httpClient, new ConfigurationsApiClient(httpClient, CreateSdkConfiguration(settings)));
    }

    // The handlers of one transport. Every call builds a new pipeline, so every client has its own circuit breaker.
    // resilience: in place of the options of the settings; null takes those.
    public static HttpClient CreateHttpClient(StorytellerSettings settings, StorytellerResilienceOptions? resilience = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var certificate = settings.Credential?.ClientCertificate;

        HttpMessageHandler primary = settings.PrimaryHandler is { } replacement
            ? new NonDisposingHandler(replacement)
            : CreatePrimaryHandler(settings.ConfigurePrimaryHandler, certificate);

        // A new pipeline per transport: it holds the state of its circuit breaker.
        HttpMessageHandler handler = new ResilienceHandler(StorytellerResilience.CreatePipeline(resilience ?? settings.Resilience))
        {
            InnerHandler = new RetryAfterHandler(settings.RetryAfterPause, primary),
        };

        if (settings.Credential is { } credential)
        {
            handler = new StorytellerCredentialHandler(credential, handler);
        }

        // ReadTimeout and the caller's token bound a whole run; attempt timeouts bound a request.
        return new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    // The SDK configuration of a client over CreateHttpClient. AccessTokenFactory stays null: the credential handler sets
    // Authorization, and PrepareRequest would set it too.
    public static ISdkConfiguration CreateSdkConfiguration(StorytellerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var certificate = settings.Credential?.ClientCertificate;

        return new SdkConfiguration
        {
            BaseUrl = settings.Endpoint.AbsoluteUri,
            AccessTokenFactory = null,
            ClientCertificate = certificate,
            ClientCertificateHeaderName = certificate is not null && StorytellerUrlRule.IsLocalHttp(settings.Endpoint) ? LocalCertificateHeaderName : null,
        };
    }

    internal static SocketsHttpHandler CreatePrimaryHandler(Action<SocketsHttpHandler>? configure, X509Certificate2? certificate)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = PooledConnectionLifetime,
        };

        configure?.Invoke(handler);

        // Again after the callback: a proxy setting must drop neither.
        handler.AllowAutoRedirect = false;

        if (certificate is not null)
        {
            handler.SslOptions.ClientCertificates = [certificate];
        }

        return handler;
    }

    // The handler of a test belongs to the test, which may hand it to several transports in turn.
    private sealed class NonDisposingHandler : DelegatingHandler
    {
        public NonDisposingHandler(HttpMessageHandler innerHandler)
            : base(innerHandler)
        {
        }

        protected override void Dispose(bool disposing)
        {
            // The inner handler is not disposed.
        }
    }
}
