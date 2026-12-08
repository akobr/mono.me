using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.Api.ConditionalReads;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Json;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Binding.Language;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Json;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Transferring;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Extensions.OpenApi;
using Microsoft.Azure.Functions.Worker.Extensions.OpenApi.Functions;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api;

// The worker's middleware and the services of the API, which Program.cs registers in its host builder; a test builds the
// same graph from them (ApiServiceGraphTests).
internal static class ApiServices
{
    public static void AddMiddleware(IFunctionsWorkerApplicationBuilder worker, IConfiguration configuration)
    {
        // worker.UseNewtonsoftJson(new JsonSerializerSettings
        // {
        //     NullValueHandling = NullValueHandling.Ignore,
        //     ContractResolver = new DefaultContractResolver { NamingStrategy = new DefaultNamingStrategy() },
        //     Converters = new List<JsonConverter> { new StringEnumConverter(new DefaultNamingStrategy()) },
        // });

        // First, when errors go to Sentry: the invocation's scope (route template, function, its own breadcrumbs) must
        // wrap the error log of ExceptionHandlingMiddleware.
        if (configuration.IsErrorReportingEnabled())
        {
            worker.UseMiddleware<SentryScopeMiddleware>();
        }

        worker.UseMiddleware<ExceptionHandlingMiddleware>();
        worker.UseMiddleware<TransportSecurityMiddleware>();
        worker.UseMiddleware<MachineAuthenticationMiddleware>();
        worker.UseMiddleware<BearerAuthenticationMiddleware>();

        // Right after the bearer middleware, which stores the delegation: the restriction ReadOnly refuses the changes of
        // a client app that may only read, before any role check.
        worker.UseMiddleware<ActorRestrictionMiddleware>();
    }

    public static void Add(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        // First: a Debug build (DEV_AUTH) skips the checks of users, so it starts only in Development and outside the hosting
        // platforms. Nothing of the API is registered for a refused build; the exception ends the worker before it connects to
        // the host, which logs its message (a logger is not wired yet).
        DevelopmentAuthenticationGuard.Ensure(environment);

        // Registered after the OpenAPI extension's own singleton, so this one is used.
        // The extension's schema dictionary throws if two documents are built at once.
        services.AddSingleton<IOpenApiTriggerFunction>(sp =>
            new SerialOpenApiTriggerFunction(
                new OpenApiTriggerFunction(sp.GetRequiredService<IOpenApiHttpTriggerContext>())));

        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();

        // This is required to make the default JSON serializer in Azure Functions to use the same settings as the one in ASP.NET Core
        // Needed if you want to use IActionResult
        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = new NoChangeNamingPolicy();

            // Before the enum converter: a machine scope is one name, not names joined by commas and ORed.
            options.JsonSerializerOptions.Converters.Add(new MachineScopeJsonConverter());
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()); // JsonNamingPolicy.CamelCase
            options.JsonSerializerOptions.Converters.Add(new JObjectConverter());
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
            options.JsonSerializerOptions.AllowTrailingCommas = true;
        });

        services.Configure<LoggerFilterOptions>(options =>
        {
            // The Application Insights SDK adds a default logging filter that instructs ILogger to capture only Warning and more severe logs. Application Insights requires an explicit override.
            // Log levels can also be configured using appsettings.json. For more information, see https://learn.microsoft.com/en-us/azure/azure-monitor/app/worker-service#ilogger-logs
            var toRemove = options.Rules.FirstOrDefault(
                rule => rule.ProviderName == "Microsoft.Extensions.Logging.ApplicationInsights.ApplicationInsightsLoggerProvider");

            if (toRemove is not null)
            {
                options.Rules.Remove(toRemove);
            }
        });

        if (environment.IsDevelopment())
        {
            services.AddLogging(builder =>
            {
                builder.AddDebug();
            });
        }

        // Errors to Sentry next to Application Insights, only with a Sentry:Dsn (docs/Platform/Storyteller/error-reporting.md).
        services.AddErrorReporting(configuration, environment);

        // Add persistant and logic layer
        services.AddCosmosDbAnnotations(configuration, "cosmos");

        // ETag and If-None-Match on the configuration reads, and the dependency manifests that answer a resolved read with bindings without
        // evaluating it; ConditionalReads:EntityTagKey shares the tags over volatile bindings between instances.
        services.AddConditionalReads(configuration);

        // The exhibition, the demo project a newcomer may join as a Reader (v1/access/exhibition): Exhibition:Organization,
        // Exhibition:Project and Exhibition:Owner, all three or none.
        services.AddExhibition(configuration);

        // Key/value secrets: the Standard level wraps its data keys in the vault AzureKeyVaults:{KeyValues:Protection:Standard:VaultName};
        // without that vault only public pairs can be written.
        services.AddKeyVaultKeyProtection(configuration, environment);

        // The usage counters and the aggregated binding reads of key/value pairs are written every minute.
        services.AddHostedService<KeyValueUsageFlushService>();

        // Export and import of configurations: jobs in Cosmos DB, archives and the queue in AzureWebJobsStorage
        services.AddViewTransfers(configuration);
        services.AddAzureStorageViewTransfers(configuration);

        // Change events (ChangeEvents, off unless Enabled): the records of every write, the processor of the change-feed
        // trigger over the views' logs (Cosmos DB), the parking of failing groups and the queue of the deliveries in
        // AzureWebJobsStorage, the deliveries to webhooks (their HTTP client, its telemetry reduced to the host) and to
        // Event Grid (with ChangeEvents:EventGrid:Endpoint), and per instance the head monitor and the waiting slots of
        // the watch.
        services.AddChangeEvents(configuration);
        services.AddAzureStorageChangeEvents(configuration);
        services.AddAzureStorageChangeEventDeliveries(configuration);
        services.AddChangeEventDeliveryChannels(configuration);
        services.AddSingleton<ChangeEventHeadMonitor>();
        services.AddSingleton<ChangeEventWatchSlots>();

        // Add authentication by API keys
        services.AddApiKeyMachineAccess();

        // Add certificate-based machine authentication (must be after AddApiKeyMachineAccess)
        services.AddCertificateMachineAccess(configuration);

        // Override to Key Vault CA in production (comment out for local dev)
        // services.AddKeyVaultCertificateAuthority(configuration);

        // Federated machines: trusted issuers, the token exchange and Storyteller tokens (after AddCertificateMachineAccess,
        // whose router sends the Federated kind there; next to any ClientCredentials provider)
        services.AddFederatedMachineAccess(configuration);

        // One user identity provider per deployment. A missing Auth:Provider keeps Entra ID.
        var authProvider = configuration.GetSection(UserAuthenticationOptions.SectionName)["Provider"];

        if (string.IsNullOrWhiteSpace(authProvider)
            || authProvider.Equals(nameof(IdentityProviderKind.EntraId), StringComparison.OrdinalIgnoreCase))
        {
            services.AddEntraIdUserAuthentication(configuration);
        }
        else if (authProvider.Equals(nameof(IdentityProviderKind.AuthKit), StringComparison.OrdinalIgnoreCase))
        {
            services.AddAuthKitUserAuthentication(configuration);
        }
        else if (authProvider.Equals(nameof(IdentityProviderKind.Keycloak), StringComparison.OrdinalIgnoreCase))
        {
            // Users of the realm Auth:Keycloak:Issuer; Keycloak machines (the Keycloak section) are added below or not.
            services.AddKeycloakUserAuthentication(configuration);
        }
        else
        {
            throw new InvalidOperationException($"Auth:Provider '{authProvider}' is not a known identity provider.");
        }

        // The user token exchange of actors such as the MCP server (Auth:TokenExchange, POST v1/access/token): after the
        // federation, whose issuer and signing keys it shares, and the user provider, which validates the subject tokens.
        services.AddUserTokenExchange(configuration);

        // ClientCredentials machine access: at most one identity provider issues machine client
        // credentials, independently of the user provider. Projects opt in with the ClientCredentials policy.
        var authKitOptions = configuration.GetSection($"{UserAuthenticationOptions.SectionName}:AuthKit").Get<AuthKitOptions>();

        if (authKitOptions?.HasMachineAccess() == true)
        {
            // AuthKit M2M applications. AuthKitDomain alone only describes the OpenAPI flows;
            // the machine organization opts in.
            services.AddAuthKitMachineAccess(configuration);
        }

        // Or Entra ID app registrations (MachineAuth:AzureAd:TenantId, Auth:ClientId, Auth:AppRoles):
        // services.AddAzureAdMachineAccess(configuration);
        // Or Keycloak confidential clients (Keycloak section):
        // services.AddKeycloakMachineAccess(configuration);

        // Add data-bindings for configurations
        services.AddSingleton<ConfigBindingFunction>();
        services.AddSingleton<AnnotationBindingFunction>(sp =>
            new AnnotationBindingFunction(
                new Lazy<IAnnotationService>(() => sp.GetRequiredService<IAnnotationService>())));
        services
            .AddConfigurationBindings(options => options
                .AddFunction<ConfigBindingFunction>("config")
                .AddFunction<AnnotationBindingFunction>("annotation"))
            .AddAzureKeyVaultBindings(
                configuration,
                environment)
            .AddKeyValueBindings();
    }
}
