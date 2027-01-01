using System.Diagnostics;
using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Features;
using _42.Platform.Storyteller.Api.OwnConfiguration;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Credentials;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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
    public void TheSections_AreTheExhibitionTheClientsAndTheAvailability()
    {
        OwnConfigurationEntryPoint.Sections.ShouldBe([ExhibitionOptions.SectionName, ClientsOptions.SectionName, AvailabilitySection.SectionName]);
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

    [Fact]
    public void InDevelopment_BothSectionsAreRead_WithoutPins()
    {
        OwnConfigurationEntryPoint.SectionsFor(Development, Variables("http://127.0.0.1:1/api").GetValueOrDefault)
            .ShouldBe(OwnConfigurationEntryPoint.Sections);
    }

    // Outside Development the exhibition's organization and owner must be pinned in the app settings, above the platform:
    // a writer of the chain may then choose only the project.
    [Theory]
    [InlineData("Production", "__")]
    [InlineData("Staging", "__")]
    [InlineData("Production", ":")]
    public void OutsideDevelopment_WithBothPins_BothSectionsAreRead(string environment, string separator)
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables[$"Exhibition{separator}Organization"] = "fourth-wall";
        variables[$"Exhibition{separator}Owner"] = "owner-1";

        OwnConfigurationEntryPoint.SectionsFor(new TestHostEnvironment(environment), variables.GetValueOrDefault)
            .ShouldBe(OwnConfigurationEntryPoint.Sections);
    }

    // Without both pins the platform cannot reach the exhibition at all: the section is left out, and the start goes on.
    [Theory]
    [InlineData(null, null)]
    [InlineData("fourth-wall", null)]
    [InlineData(null, "owner-1")]
    [InlineData("fourth-wall", " ")]
    [InlineData("", "owner-1")]
    public void OutsideDevelopment_WithoutBothPins_TheExhibitionIsNotRead(string? organization, string? owner)
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables["Exhibition__Organization"] = organization;
        variables["Exhibition__Owner"] = owner;
        var production = new TestHostEnvironment(Environments.Production);

        OwnConfigurationEntryPoint.SectionsFor(production, variables.GetValueOrDefault).ShouldBe([ClientsOptions.SectionName, AvailabilitySection.SectionName]);
        new ConfigurationBuilder().AddOwnConfiguration(production, variables.GetValueOrDefault).Sources.ShouldHaveSingleItem();
    }

    // The project alone pins nothing: the platform could still name the organization and the owner.
    [Fact]
    public void TheProjectAsAnAppSetting_IsNoPin()
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables["Exhibition__Project"] = "toons-and-tyrants";
        variables["Exhibition__Organization"] = "fourth-wall";

        OwnConfigurationEntryPoint.IsExhibitionPinned(variables.GetValueOrDefault).ShouldBeFalse();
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

    // A deployment reads its own configuration: the variables of its hosting platform refuse only a Debug build
    // (DevelopmentAuthenticationGuard), never the source.
    [Theory]
    [MemberData(nameof(HostingVariables))]
    public void OnAHostingPlatform_TheSwitchIsTaken(string variable)
    {
        var variables = Variables("http://127.0.0.1:1/api");
        variables[variable] = "prod-2s-api-fa";

        new ConfigurationBuilder().AddOwnConfiguration(new TestHostEnvironment(Environments.Production), variables.GetValueOrDefault).Sources.ShouldHaveSingleItem();
    }

    [Fact]
    public void OnAHostingPlatform_WithoutTheSwitch_NothingHappens()
    {
        var variables = Variables("http://127.0.0.1:1/api", enabled: null);
        variables["WEBSITE_SITE_NAME"] = "prod-2s-api-fa";

        new ConfigurationBuilder().AddOwnConfiguration(Development, variables.GetValueOrDefault).Sources.ShouldBeEmpty();
    }

    // The app settings of main.bicep: the Federated machine on the user-assigned identity of the Function App. They make a
    // credential, and the source is built without a request (the credential asks the identity endpoint at its first read).
    [Fact]
    public void TheFederatedVariablesOfADeployment_MakeTheCredential()
    {
        var variables = FederatedVariables();
        var production = new TestHostEnvironment(Environments.Production);

        new ConfigurationBuilder().AddOwnConfiguration(production, variables.GetValueOrDefault).Sources.ShouldHaveSingleItem();

        var plan = OwnConfigurationEntryPoint.Plan(production, variables.GetValueOrDefault).ShouldNotBeNull();
        plan.Credential.ShouldBe(StorytellerCredentialKind.Federated);
        plan.Sections.ShouldBe(OwnConfigurationEntryPoint.Sections);
        plan.ExhibitionLeftOut.ShouldBeFalse();
        plan.IsNotFederatedOutsideDevelopment.ShouldBeFalse();
    }

    [Fact]
    public void TheStartLog_NamesTheKeyTheSectionsAndTheCredential()
    {
        var entries = StartLog(new TestHostEnvironment(Environments.Production), FederatedVariables());

        var entry = entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.Message.ShouldBe($"The API reads its own configuration {Key}, the sections Exhibition, Clients, Availability, as Federated.");
    }

    [Fact]
    public void TheStartLog_SaysWhyTheExhibitionIsLeftOut()
    {
        var variables = FederatedVariables();
        variables.Remove("Exhibition__Owner");

        var entries = StartLog(new TestHostEnvironment(Environments.Production), variables);

        entries.Count.ShouldBe(2);
        entries[0].Message.ShouldContain("the sections Clients, Availability,");
        entries[1].Level.ShouldBe(LogLevel.Information);
        entries[1].Message.ShouldBe("The section Exhibition is not read from the platform: outside Development both Exhibition__Organization and Exhibition__Owner must be set as app settings.");
    }

    // A secret in the app settings works, for an emergency, and is warned about; locally an API key is the usual machine.
    [Fact]
    public void TheStartLog_WarnsOfAnApiKeyOutsideDevelopment_Only()
    {
        var variables = Variables("http://127.0.0.1:1/api");

        var production = StartLog(new TestHostEnvironment(Environments.Production), variables);
        var development = StartLog(Development, variables);

        production.ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("with the credential kind ApiKey, not Federated, outside Development", StringComparison.Ordinal));
        production.ShouldAllBe(entry => !entry.Message.Contains(ApiKey, StringComparison.Ordinal));
        development.ShouldHaveSingleItem().Message.ShouldContain("as ApiKey.");
    }

    [Fact]
    public void WithoutTheSwitch_NothingIsLogged()
    {
        var services = new ServiceCollection().AddOwnConfigurationLog(Development, Variables("http://127.0.0.1:1/api", enabled: null).GetValueOrDefault);

        services.ShouldBeEmpty();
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

    // End to end in production: the app settings pin the organization and the owner, so the host starts with the pinned
    // exhibition that waits for its project (a start ValidateOnStart lets through), and then takes only the project of the
    // platform's Exhibition: the organization and the owner of the document never apply.
    [Fact]
    public async Task InProduction_TheHost_TakesOnlyTheProjectOfThePinnedExhibition()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string document = """
            {
              "Exhibition": { "Organization": "elsewhere", "Project": "toons-and-tyrants", "Owner": "intruder" },
              "Clients": { "AdminUi": { "SentryDsn": "https://key@o1.ingest.de.sentry.io/2" } }
            }
            """;
        await using var platform = await StartPlatformAsync(document, cancellationToken);
        var variables = Variables($"{platform.BaseUrl}/api");
        variables["Exhibition__Organization"] = "fourth-wall";
        variables["Exhibition__Owner"] = "owner-1";

        // The pins as the environment gives them, above the platform's source (which goes below the environment).
        var pins = new Dictionary<string, string?>
        {
            ["Exhibition:Organization"] = "fourth-wall",
            ["Exhibition:Owner"] = "owner-1",
        };
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration
                .AddEnvironmentVariables()
                .AddOwnConfiguration(new TestHostEnvironment(Environments.Production), variables.GetValueOrDefault)
                .AddInMemoryCollection(pins))
            .ConfigureServices((context, services) => services
                .AddStorytellerConfiguration()
                .AddExhibition(context.Configuration, ownConfigurationEnabled: true)
                .AddClientsConfiguration(context.Configuration))
            .Build();
        var monitor = host.Services.GetRequiredService<IOptionsMonitor<ExhibitionOptions>>();

        monitor.CurrentValue.IsPinned.ShouldBeTrue();
        monitor.CurrentValue.IsValid.ShouldBeTrue();

        await host.StartAsync(cancellationToken);
        await WaitUntilAsync(() => monitor.CurrentValue.IsConfigured, cancellationToken);

        monitor.CurrentValue.ProjectKey.ShouldBe("fourth-wall.toons-and-tyrants");
        monitor.CurrentValue.Owner.ShouldBe("owner-1");
        host.Services.GetRequiredService<IOptionsMonitor<ClientsOptions>>().CurrentValue.AdminUi!.SentryDsn.ShouldBe("https://key@o1.ingest.de.sentry.io/2");

        await host.StopAsync(cancellationToken);
    }

    // End to end: what the platform turns off applies without a restart, and a decision made before the first read waits for
    // it (424-458). The own machine is an ApiKey one here, which the document can't turn off.
    [Fact]
    public async Task TheHost_TakesWhatTheDeploymentOffersFromThePlatform()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string document = """
            {
              "Availability": {
                "MachineKinds": { "ClientCredentials": false, "ApiKey": false },
                "SecretLevels": { "Byok": false }
              }
            }
            """;
        await using var platform = await StartPlatformAsync(document, cancellationToken);
        var variables = Variables($"{platform.BaseUrl}/api");
        var logger = new CapturingLogger<PlatformAvailability>();
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration
                .AddOwnConfiguration(Development, variables.GetValueOrDefault)
                .AddInMemoryCollection(new Dictionary<string, string?> { ["KeyValues:DisabledProtections:0"] = "Hsm" }))
            .ConfigureServices((context, services) => services
                .AddStorytellerConfiguration()
                .AddSingleton(TimeProvider.System)
                .AddSingleton<ILogger<PlatformAvailability>>(logger)
                .Configure<KeyValueOptions>(context.Configuration.GetSection(KeyValueOptions.SectionName))
                .TryAddDeploymentAvailability()
                .AddPlatformAvailability(Development, variables.GetValueOrDefault))
            .Build();
        var availability = host.Services.GetServices<IDeploymentAvailability>().ShouldHaveSingleItem().ShouldBeOfType<PlatformAvailability>();

        availability.Current.IsOffered(MachineCredentialKind.ClientCredentials).ShouldBeTrue("nothing has been read yet");
        await host.StartAsync(cancellationToken);
        var offered = await availability.GetForAsync(MachineCredentialKind.ClientCredentials, cancellationToken);

        offered.IsOffered(MachineCredentialKind.ClientCredentials).ShouldBeFalse();
        offered.IsOffered(MachineCredentialKind.ApiKey).ShouldBeTrue();
        offered.DisabledProtections.ShouldBe([KeyValueProtection.Hsm, KeyValueProtection.Byok]);
        logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem().Message.ShouldContain("Availability:MachineKinds:ApiKey can't be turned off here");

        await host.StopAsync(cancellationToken);
    }

    // The provider takes a document back as a whole when one section of it is wrong. What it turns off stays off: at the
    // first document of a new instance, and at a change on a running one.
    [Fact]
    public async Task AMistakeInAnotherSection_DoesNotTurnAFeatureOnAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var platform = await StartPlatformAsync(Content("eu.i.posthog.com", """ "Hyok": false """), cancellationToken);
        var variables = Variables($"{platform.BaseUrl}/api");
        var logger = new CapturingLogger<PlatformAvailability>();
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddOwnConfiguration(Development, variables.GetValueOrDefault))
            .ConfigureServices((context, services) => services
                .AddStorytellerConfiguration()
                .AddSingleton(TimeProvider.System)
                .AddSingleton<ILogger<PlatformAvailability>>(logger)
                .AddClientsConfiguration(context.Configuration)
                .TryAddDeploymentAvailability()
                .AddPlatformAvailability(Development, variables.GetValueOrDefault))
            .Build();
        await host.StartAsync(cancellationToken);
        var availability = host.Services.GetRequiredService<IDeploymentAvailability>();
        var clients = host.Services.GetRequiredService<IOptionsMonitor<ClientsOptions>>();
        var refresher = host.Services.GetRequiredService<IStorytellerConfigurationRefresherProvider>().Refreshers.ShouldHaveSingleItem();

        (await availability.GetForAsync(KeyValueProtection.Hyok, cancellationToken)).DisabledProtections.ShouldBe([KeyValueProtection.Hyok]);
        await WaitUntilAsync(() => refresher.Status.IsRolledBack, cancellationToken);
        availability.Current.DisabledProtections.ShouldBe([KeyValueProtection.Hyok]);
        (clients.CurrentValue.Sform?.PostHogHost).ShouldBeNull();

        platform.Content = Content("https://eu.i.posthog.com", """ "Hyok": true """);
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeTrue();
        availability.Current.DisabledProtections.ShouldBeEmpty();
        clients.CurrentValue.Sform!.PostHogHost.ShouldBe("https://eu.i.posthog.com");

        platform.Content = Content("us.i.posthog.com", """ "Byok": false """);
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeFalse();
        availability.Current.DisabledProtections.ShouldBe([KeyValueProtection.Byok]);
        clients.CurrentValue.Sform!.PostHogHost.ShouldBe("https://eu.i.posthog.com", "the settings of the clients go back");

        // The operator repairs it with the document from before, which turns nothing off. Then the other way round.
        platform.Content = Content("https://eu.i.posthog.com", """ "Hyok": true """);
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeTrue();
        availability.Current.DisabledProtections.ShouldBeEmpty();

        platform.Content = Content("https://eu.i.posthog.com", """ "Hyok": false """);
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeTrue();
        platform.Content = Content("us.i.posthog.com", string.Empty);
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeFalse();
        platform.Content = Content("https://eu.i.posthog.com", """ "Hyok": false """);
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeTrue();
        availability.Current.DisabledProtections.ShouldBe([KeyValueProtection.Hyok]);

        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Warning);
        await host.StopAsync(cancellationToken);

        static string Content(string host, string levels) => $$"""{ "Clients": { "Sform": { "PostHogHost": "{{host}}" } }, "Availability": { "SecretLevels": { {{levels}} } } }""";
    }

    // The switch of the admin UI (424-607) is a JSON boolean in the document. One that is neither true nor false is a mistake
    // like any other in the section: the document goes back, and the setting from before stays.
    [Fact]
    public async Task TheSwitchOfTheAdminUi_AppliesWithoutARestart_AndAWrongOneIsRolledBack()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var platform = await StartPlatformAsync(Content("false"), cancellationToken);
        var variables = Variables($"{platform.BaseUrl}/api");
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddOwnConfiguration(Development, variables.GetValueOrDefault))
            .ConfigureServices((context, services) => services
                .AddStorytellerConfiguration()
                .AddClientsConfiguration(context.Configuration))
            .Build();
        await host.StartAsync(cancellationToken);
        var clients = host.Services.GetRequiredService<IOptionsMonitor<ClientsOptions>>();
        var refresher = host.Services.GetRequiredService<IStorytellerConfigurationRefresherProvider>().Refreshers.ShouldHaveSingleItem();
        await WaitUntilAsync(() => clients.CurrentValue.AdminUi is not null, cancellationToken);

        bool.Parse(clients.CurrentValue.AdminUi!.ShowNotOffered!).ShouldBeFalse();

        platform.Content = Content("\"never\"");
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeFalse();
        bool.Parse(clients.CurrentValue.AdminUi!.ShowNotOffered!).ShouldBeFalse();

        platform.Content = Content("true");
        (await refresher.TryRefreshAsync(cancellationToken)).ShouldBeTrue();
        bool.Parse(clients.CurrentValue.AdminUi!.ShowNotOffered!).ShouldBeTrue();

        await host.StopAsync(cancellationToken);

        static string Content(string value) => $$"""{ "Clients": { "AdminUi": { "ShowNotOffered": {{value}} } } }""";
    }

    // What AddOwnConfigurationLog logs when the host starts.
    private static List<CapturingLogger<OwnConfigurationStartupLog>.Entry> StartLog(IHostEnvironment environment, Dictionary<string, string?> variables)
    {
        var logger = new CapturingLogger<OwnConfigurationStartupLog>();
        using var services = new ServiceCollection()
            .AddSingleton<ILogger<OwnConfigurationStartupLog>>(logger)
            .AddOwnConfigurationLog(environment, variables.GetValueOrDefault)
            .BuildServiceProvider();

        foreach (var service in services.GetServices<IHostedService>())
        {
            service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        return [.. logger.Entries];
    }

    // The app settings of a deployment (main.bicep, ownConfigurationEnabled): no secret at all.
    private static Dictionary<string, string?> FederatedVariables()
    {
        var variables = Variables("https://api.2s.42for.net/api");
        variables.Remove("STORYTELLER_API_KEY");
        variables["STORYTELLER_CLIENT_ID"] = "7d0c4bc6-0c0a-4b5e-9f6a-3f1d2a1b0c9e";
        variables["STORYTELLER_MANAGED_IDENTITY_RESOURCE"] = "api://8e6538ee-d6cf-49f6-9663-efbcebd0b12f";
        variables["STORYTELLER_MANAGED_IDENTITY_CLIENT_ID"] = "3b1f0a52-6c55-4f0e-a0d4-5f2b7c9e8d10";
        variables["STORYTELLER_REFRESH_INTERVAL"] = "150s";
        variables["Exhibition__Organization"] = "fourth-wall";
        variables["Exhibition__Owner"] = "owner-1";
        variables["WEBSITE_SITE_NAME"] = "prod-2s-api-fa";
        return variables;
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
        var platform = new FakePlatform(app) { Content = content };

        app.MapGet("/api/v1/acme/billing/default/configuration/{key}/resolved", (HttpContext context, string key) =>
        {
            platform.Record(context.Request.Headers.Authorization.ToString());
            context.Response.Headers.ETag = $"W/\"r.{platform.Content.GetHashCode():x8}00000000000000\"";
            context.Response.Headers.CacheControl = "private, no-cache";
            return Results.Text(
                $$"""{ "AnnotationKey": "{{key}}", "Version": 1, "Content": {{platform.Content}}, "Modified": { "At": "2026-12-01T08:00:00Z", "By": { "Kind": "Account", "Id": "user_1" } }, "Hash": "a1" }""",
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

        // The document it answers with, each under a tag of its own.
        public string Content { get; set; } = "{}";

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
