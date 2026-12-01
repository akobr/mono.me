using System.Net;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using Polly;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// What AddExhibitionService registers beside the pipeline: the clock, the service defaults, and both only once.
public sealed class ServiceDefaultsTests
{
    [Fact]
    public async Task TimeProvider_IsTheSystemsByDefault()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        host.Services.GetRequiredService<TimeProvider>().ShouldBeSameAs(TimeProvider.System);
    }

    [Fact]
    public async Task TimeProvider_ThatIsRegisteredAlready_Stays()
    {
        var clock = new FakeTimeProvider();

        await using var host = await ExhibitionTestHost.StartAsync(services: services => services.AddSingleton<TimeProvider>(clock));

        host.Services.GetRequiredService<TimeProvider>().ShouldBeSameAs(clock);
        host.Services.GetServices<TimeProvider>().Count().ShouldBe(1);
    }

    [Fact]
    public async Task Options_AreWhatTheServiceSaidInCode()
    {
        await using var host = await ExhibitionTestHost.StartAsync(configure: options =>
        {
            options.ServiceName = "director";
            options.AllowAuthorizationHeader = true;
        });

        var options = host.Services.GetRequiredService<IOptions<ExhibitionServiceOptions>>().Value;

        options.ServiceName.ShouldBe("director");
        options.AllowAuthorizationHeader.ShouldBeTrue();
    }

    // The health endpoints of the defaults exist in Development only. They fail when the defaults were added twice
    // (two checks of one name), so this also holds the second call of AddExhibitionService to its options.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HealthEndpoints_AnswerInDevelopment(bool twice)
    {
        await using var host = await ExhibitionTestHost.StartAsync(environment: "Development", twice: twice);

        (await host.StatusOfAsync(Requests.Get("/health"))).ShouldBe(HttpStatusCode.OK);
        (await host.StatusOfAsync(Requests.Get("/alive"))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task HealthEndpoints_AreNotThereInProduction()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        (await host.StatusOfAsync(Requests.Get("/health"))).ShouldBe(HttpStatusCode.NotFound);
    }

    // A second pipeline would count every request twice and halve the limits.
    [Fact]
    public async Task CalledTwice_ThePipelineIsThereOnce()
    {
        await using var host = await ExhibitionTestHost.StartAsync(twice: true);

        for (var call = 0; call < ExhibitionTestHost.Actions; call++)
        {
            (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.OK);
        }

        (await host.StatusOfAsync(Requests.Post("/api/things"))).ShouldBe(HttpStatusCode.TooManyRequests);
        host.Services.GetServices<IValidateOptions<ExhibitionCorsOptions>>().Count().ShouldBe(1);
    }

    // The service defaults put the standard resilience handler on every HttpClient: a failed call is sent again. A
    // client whose calls must go out once (the Director's writes) removes it with RemoveAllResilienceHandlers.
    [Fact]
    public async Task HttpClients_RetryByDefault_AndAClientCanOptOut()
    {
        var retried = new CountingHandler();
        var once = new CountingHandler();

        await using var host = await ExhibitionTestHost.StartAsync(services: services =>
        {
            // The defaults' own delays would make the test wait for seconds.
            services.ConfigureAll<HttpStandardResilienceOptions>(options =>
            {
                options.Retry.Delay = TimeSpan.FromMilliseconds(1);
                options.Retry.BackoffType = DelayBackoffType.Constant;
                options.Retry.UseJitter = false;
            });

            services.AddHttpClient("retried").ConfigurePrimaryHttpMessageHandler(() => retried);

#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental; it is what a service calls to drop the defaults' handler.
            services.AddHttpClient("once").RemoveAllResilienceHandlers().ConfigurePrimaryHttpMessageHandler(() => once);
#pragma warning restore EXTEXP0001
        });

        var clients = host.Services.GetRequiredService<IHttpClientFactory>();
        using var first = await clients.CreateClient("retried").GetAsync("http://platform.test/");
        using var second = await clients.CreateClient("once").GetAsync("http://platform.test/");

        first.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        second.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        retried.Calls.ShouldBeGreaterThan(1);
        once.Calls.ShouldBe(1);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
