using _42.Platform.Storyteller.Sdk.Configuring.Settings;
using _42.Platform.Storyteller.Sdk.Configuring.Transport;
using _42.Platform.Storyteller.Sdk.Resilience;

namespace _42.Platform.Storyteller.Sdk.Hosting.Reading;

// The HttpClient of the catalog and the SDK's annotations client over it, with the provider's handlers: the credential
// of the Hosting settings, a circuit breaker of its own, and the primary handler. Disposing it closes the connections;
// a request still in flight then fails.
internal sealed class CatalogTransport : IDisposable
{
    // One more than the calls of two failed polls in which one call answers and the next one fails.
    private const int InformerMinimumThroughput = 5;

    private int _isDisposed;

    // resilience: in place of the options of the settings; null takes those.
    public CatalogTransport(StorytellerSettings settings, StorytellerResilienceOptions? resilience = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        HttpClient = TransportFactory.CreateHttpClient(settings, resilience);
        Client = new AnnotationsApiClient(HttpClient, TransportFactory.CreateSdkConfiguration(settings));
    }

    public HttpClient HttpClient { get; }

    public IAnnotationsApiClient Client { get; }

    public bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;

    // For the informer of the subscriptions alone. The failures of who am I and of the watches next to it do not open its
    // circuit, and neither do two failed polls of its own, also when a part of the platform answers: the circuit would
    // refuse the poll after 30 seconds, and a start that waits for the subscriptions would run out of its StartTimeout.
    public static CatalogTransport ForInformer(StorytellerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var resilience = settings.Resilience.Clone();
        resilience.MinimumThroughput = Math.Max(resilience.MinimumThroughput, InformerMinimumThroughput);
        return new CatalogTransport(settings, resilience);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) == 0)
        {
            HttpClient.Dispose();
        }
    }
}
