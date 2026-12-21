using _42.Platform.Storyteller.Api.Clients;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Clients;

// The settings of the platform's own clients (section Clients): anybody can read them, so only the public kind of each
// value is taken; anything else stops the start.
public class ClientsOptionsTests
{
    private const string Dsn = "https://0123456789abcdef@o1.ingest.de.sentry.io/2";
    private const string Token = "phc_test-Token_1";
    private const string Host = "https://eu.i.posthog.com";

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("", "", "")]
    [InlineData(" ", null, "")]
    [InlineData(Dsn, Token, Host)]
    [InlineData(null, Token, "https://ph.example.com/ingest/")]
    public async Task PublicOrBlankValues_Start(string? dsn, string? token, string? host)
    {
        using var app = Build(dsn, token, host);

        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    // An older DSN carries a secret after the key; the others are no DSN at all.
    [Theory]
    [InlineData("https://0123456789abcdef:s3cret@o1.ingest.de.sentry.io/2")]
    [InlineData("https://o1.ingest.de.sentry.io/2")]
    [InlineData("https://0123456789abcdef@o1.ingest.de.sentry.io")]
    [InlineData("http://0123456789abcdef@o1.ingest.de.sentry.io/2")]
    [InlineData("https://0123456789abcdef@o1.ingest.de.sentry.io/2?a=1")]
    [InlineData(Dsn + " ")]
    [InlineData("not a dsn")]
    public Task ADsnThatIsNotPublic_StopsTheStart(string dsn)
    {
        return StopsTheStartAsync(dsn, Token, Host, "SentryDsn", dsn);
    }

    // phx_ is a personal API key of PostHog, which reads and writes the project.
    [Theory]
    [InlineData("phx_personal-key")]
    [InlineData("phc_$")]
    [InlineData("phc_with space")]
    [InlineData("@kv(posthog/token)")]
    [InlineData(" " + Token)]
    public Task ATokenThatIsNoProjectToken_StopsTheStart(string token)
    {
        return StopsTheStartAsync(Dsn, token, Host, "PostHogProjectToken", token);
    }

    [Theory]
    [InlineData("http://eu.i.posthog.com")]
    [InlineData("eu.i.posthog.com")]
    [InlineData("https://user:password@eu.i.posthog.com")]
    [InlineData("https://eu.i.posthog.com/#fragment")]
    [InlineData(Host + " ")]
    public Task AHostThatIsNoPlainHttpsUrl_StopsTheStart(string host)
    {
        return StopsTheStartAsync(Dsn, Token, host, "PostHogHost", host);
    }

    // The message names the setting, and never the value: it may be the secret that was refused.
    private static async Task StopsTheStartAsync(string? dsn, string? token, string? host, string setting, string value)
    {
        foreach (var client in new[] { "Sform", "AdminUi" })
        {
            using var app = Build(dsn, token, host, client);

            var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

            exception.Failures.ShouldHaveSingleItem().ShouldStartWith($"Clients:{client}:{setting} ", Case.Sensitive);
            exception.Message.ShouldNotContain(value, Case.Insensitive);
        }
    }

    private static IHost Build(string? dsn, string? token, string? host, string client = "Sform")
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Clients:{client}:SentryDsn"] = dsn,
                [$"Clients:{client}:PostHogProjectToken"] = token,
                [$"Clients:{client}:PostHogHost"] = host,
            }.Where(setting => setting.Value is not null))
            .Build();

        return new HostBuilder().ConfigureServices(services => services.AddClientsConfiguration(configuration)).Build();
    }
}
