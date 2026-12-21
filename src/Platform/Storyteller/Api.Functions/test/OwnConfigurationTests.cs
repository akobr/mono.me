using System.Diagnostics;
using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.OwnConfiguration;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Sdk.Configuring;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The API's own configuration (Program.cs: AddOwnConfiguration and AddStorytellerConfiguration), against a stand-in of the
// platform that serves the resolved configuration of the API's key.
public sealed class OwnConfigurationTests
{
    private const string Key = "@acme.billing.default.exe.42.storyteller.system";
    private const string ApiKey = "2s.YWNtZTpiaWxsaW5nOm1hY2hpbmUtMQ.k3y-s3cret";

    // Every setting the API reads besides its sections, as a writer of the configuration's chain could put it there.
    private const string Document = """
        {
          "Exhibition": { "Organization": "fourth-wall", "Project": "toons-and-tyrants", "Owner": "owner-1" },
          "Clients": { "Sform": { "PostHogProjectToken": "phc_platform" } },
          "Auth": { "Provider": "Keycloak", "StepUp": { "Enabled": false } },
          "MachineAuth": { "Federation": { "AllowPrivateNetworks": true } },
          "AllowedHosts": "*",
          "Kestrel": { "Endpoints": { "Http": { "Url": "http://0.0.0.0:80" } } },
          "ConditionalReads": { "EntityTagKey": "c2VjcmV0LWtleS1vZi1hdC1sZWFzdC0zMi1ieXRlcy0hISE=" },
          "IsSystem": true
        }
        """;

    private static readonly IHostEnvironment Development = new TestHostEnvironment(Environments.Development);

    [Fact]
    public void TheSections_AreTheExhibitionAndTheClients()
    {
        OwnConfigurationEntryPoint.Sections.ShouldBe([ExhibitionOptions.SectionName, ClientsOptions.SectionName]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    [InlineData(" False ")]
    public void WithoutTheSwitch_NothingIsAdded_AlsoWithTheVariablesOfAMachine(string? enabled)
    {
        var builder = new ConfigurationBuilder().AddEnvironmentVariables();
        var variables = Variables("http://127.0.0.1:1/api", enabled);

        builder.AddOwnConfiguration(Development, variables.GetValueOrDefault);

        builder.Sources.ShouldHaveSingleItem().ShouldBeOfType<EnvironmentVariablesConfigurationSource>();
    }

    [Fact]
    public void ASwitchThatIsNoBoolean_StopsTheStart()
    {
        Should.Throw<InvalidOperationException>(() => new ConfigurationBuilder().AddOwnConfiguration(Development, Variables("http://127.0.0.1:1/api", "yes").GetValueOrDefault))
            .Message.ShouldContain(OwnConfigurationEntryPoint.EnabledVariable);
    }

    [Fact]
    public void TheSwitchWithoutAnEndpoint_StopsTheStart()
    {
        var variables = Variables(null);

        Should.Throw<StorytellerConfigurationException>(() => new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault))
            .Message.ShouldContain("STORYTELLER_ENDPOINT");
    }

    // A Release API without a credential would read anonymously and get 401 at every poll; a Debug API serves its own
    // read without one, as the actor System. The workflow of the API's tests runs both builds.
    [Fact]
    public void ACredential_IsRequired_InABuildThatChecksUsers()
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables.Remove("STORYTELLER_API_KEY");

        if (OwnConfigurationEntryPoint.RequiresCredential)
        {
            Should.Throw<InvalidOperationException>(() => new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault))
                .Message.ShouldContain("no credential variable");
        }
        else
        {
            new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault).Sources.ShouldHaveSingleItem();
        }
    }

    // Until phase 2 pins the exhibition's owner and organization in the app settings, any writer of the chain could name any
    // project as the exhibition: the own configuration runs in Development only.
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void OutsideDevelopment_TheSwitchStopsTheStart(string environment)
    {
        var exception = Should.Throw<InvalidOperationException>(() => new ConfigurationBuilder()
            .AddOwnConfiguration(new TestHostEnvironment(environment), Variables("http://127.0.0.1:1/api").GetValueOrDefault));

        exception.Message.ShouldContain(OwnConfigurationEntryPoint.EnabledVariable);
        exception.Message.ShouldContain(environment);
    }

    [Fact]
    public void OutsideDevelopment_WithoutTheSwitch_NothingHappens()
    {
        var variables = Variables("http://127.0.0.1:1/api", enabled: null);

        new ConfigurationBuilder().AddOwnConfiguration(new TestHostEnvironment("Production"), variables.GetValueOrDefault).Sources.ShouldBeEmpty();
    }

    public static TheoryData<string> HostingVariables()
    {
        return [.. DevelopmentAuthenticationGuard.HostingVariables];
    }

    // A deployment whose environment was set to Development: the variables of its platform refuse it, in every build.
    [Theory]
    [MemberData(nameof(HostingVariables))]
    public void OnAHostingPlatform_TheSwitchStopsTheStart_AlsoInDevelopment(string variable)
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables[variable] = "prod-2s-api-fa";

        var exception = Should.Throw<InvalidOperationException>(() => new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault));

        exception.Message.ShouldContain(OwnConfigurationEntryPoint.EnabledVariable);
        exception.Message.ShouldContain(variable);
        exception.Message.ShouldNotContain("prod-2s-api-fa");
    }

    [Theory]
    [MemberData(nameof(HostingVariables))]
    public void AnEmptyHostingVariable_IsNoHostingPlatform(string variable)
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables[variable] = string.Empty;

        new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault).Sources.ShouldHaveSingleItem();
    }

    [Fact]
    public void OnAHostingPlatform_WithoutTheSwitch_NothingHappens()
    {
        var variables = Variables("http://127.0.0.1:1/api", enabled: null);
        variables["WEBSITE_SITE_NAME"] = "prod-2s-api-fa";

        new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault).Sources.ShouldBeEmpty();
    }

    // The API keeps no disk cache, which would be applied at every start, and Optional means nothing to a deferred source.
    [Fact]
    public void TheSource_SeesEveryVariableButTheCacheAndOptional()
    {
        var visible = OwnConfigurationEntryPoint.Visible(Variables("http://127.0.0.1:1/api").GetValueOrDefault);

        visible("STORYTELLER_CACHE_DIR").ShouldBeNull();
        visible("STORYTELLER_OPTIONAL").ShouldBeNull();
        visible("STORYTELLER_ENDPOINT").ShouldBe("http://127.0.0.1:1/api");
        visible("STORYTELLER_KEY").ShouldBe(Key);
        visible("STORYTELLER_API_KEY").ShouldBe(ApiKey);
    }

    // The source goes below the environment variables (the app settings), and a platform that does not answer never
    // holds the build: the start is deferred.
    [Fact]
    public void TheSource_GoesBelowTheAppSettings_AndTheBuildDoesNotWait()
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection([]).AddEnvironmentVariables();
        var watch = Stopwatch.StartNew();

        builder.AddOwnConfiguration(Development, Variables("http://127.0.0.1:1/api").GetValueOrDefault);
        using var root = (IDisposable)builder.Build();

        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        builder.Sources.Select(source => source.GetType().Name).ShouldBe(
        [
            "MemoryConfigurationSource",
            "StorytellerConfigurationSource",
            nameof(EnvironmentVariablesConfigurationSource),
        ]);
        ((IConfiguration)root)[$"{ExhibitionOptions.SectionName}:{nameof(ExhibitionOptions.Organization)}"].ShouldBeNull();
    }

    // End to end: the host starts without the platform's answer, reads the configuration once it has started, and takes
    // the exhibition, the settings of the clients and nothing else of the document; their monitors follow it.
    [Fact]
    public async Task TheHost_TakesItsSectionsFromThePlatform_AndNothingElse()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var platform = await StartPlatformAsync(Document, cancellationToken);
        var variables = Variables($"{platform.BaseUrl}/api");
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration
                .AddEnvironmentVariables()
                .AddOwnConfiguration(Development, variables.GetValueOrDefault))
            .ConfigureServices((context, services) => services
                .AddStorytellerConfiguration()
                .AddExhibition(context.Configuration)
                .AddClientsConfiguration(context.Configuration))
            .Build();
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        var monitor = host.Services.GetRequiredService<IOptionsMonitor<ExhibitionOptions>>();

        platform.Requests.ShouldBe(0);

        await host.StartAsync(cancellationToken);
        await WaitUntilAsync(() => monitor.CurrentValue.IsConfigured, cancellationToken);

        monitor.CurrentValue.ProjectKey.ShouldBe("fourth-wall.toons-and-tyrants");
        monitor.CurrentValue.Owner.ShouldBe("owner-1");
        host.Services.GetRequiredService<IOptionsMonitor<ClientsOptions>>().CurrentValue.Sform!.PostHogProjectToken.ShouldBe("phc_platform");
        configuration["Auth:Provider"].ShouldBeNull();
        configuration["Auth:StepUp:Enabled"].ShouldBeNull();
        configuration["MachineAuth:Federation:AllowPrivateNetworks"].ShouldBeNull();
        configuration["AllowedHosts"].ShouldBeNull();
        configuration["Kestrel:Endpoints:Http:Url"].ShouldBeNull();
        configuration["ConditionalReads:EntityTagKey"].ShouldBeNull();
        configuration["IsSystem"].ShouldBeNull();
        platform.Authorization.ShouldBe($"ApiKey {ApiKey}");

        await host.StopAsync(cancellationToken);
    }

    private static Dictionary<string, string?> Variables(string? endpoint, string? enabled = "true")
    {
        return new Dictionary<string, string?>
        {
            [OwnConfigurationEntryPoint.EnabledVariable] = enabled,
            ["STORYTELLER_ENDPOINT"] = endpoint,
            ["STORYTELLER_KEY"] = Key,
            ["STORYTELLER_API_KEY"] = ApiKey,

            // The API never takes these two: a cache directory or an option that does not parse changes nothing.
            ["STORYTELLER_CACHE_DIR"] = "/var/cache/storyteller",
            ["STORYTELLER_OPTIONAL"] = "maybe",
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(TimeSpan.FromSeconds(30));

        while (!condition())
        {
            await Task.Delay(20, patience.Token);
        }
    }

    // Kestrel on a free loopback port, answering the resolved read of the API's key with the document.
    private static async Task<FakePlatform> StartPlatformAsync(string content, CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var platform = new FakePlatform(app);

        app.MapGet("/api/v1/acme/billing/default/configuration/{key}/resolved", (HttpContext context, string key) =>
        {
            platform.Record(context.Request.Headers.Authorization.ToString());
            context.Response.Headers.ETag = "W/\"r.0000000000000000000001\"";
            context.Response.Headers.CacheControl = "private, no-cache";
            return Results.Text(
                $$"""{ "AnnotationKey": "{{key}}", "Version": 1, "Content": {{content}}, "Modified": { "At": "2026-12-01T08:00:00Z", "By": { "Kind": "Account", "Id": "user_1" } }, "Hash": "a1" }""",
                "application/json");
        });

        await app.StartAsync(cancellationToken);
        platform.BaseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return platform;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } = "42.Platform.Storyteller.Api.Functions";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private sealed class FakePlatform : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private int _requests;

        public FakePlatform(WebApplication app)
        {
            _app = app;
        }

        public string BaseUrl { get; set; } = string.Empty;

        public int Requests => Volatile.Read(ref _requests);

        public string? Authorization { get; private set; }

        public void Record(string authorization)
        {
            Authorization = authorization;
            Interlocked.Increment(ref _requests);
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
