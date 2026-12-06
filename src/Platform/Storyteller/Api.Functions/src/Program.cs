using System.Text.Json.Serialization;
using _42.Platform.Storyteller;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api;
using _42.Platform.Storyteller.Api.Agreements;
using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.ConditionalReads;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Health;
using _42.Platform.Storyteller.Api.Json;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.OwnConfiguration;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Binding.Language;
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

// First, before anything uses a Regex: the default match timeout is infinite unless it is set, and Regex reads it once.
ProcessDefaults.Apply();

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication((context, worker) =>
    {
        // worker.UseNewtonsoftJson(new JsonSerializerSettings
        // {
        //     NullValueHandling = NullValueHandling.Ignore,
        //     ContractResolver = new DefaultContractResolver { NamingStrategy = new DefaultNamingStrategy() },
        //     Converters = new List<JsonConverter> { new StringEnumConverter(new DefaultNamingStrategy()) },
        // });

        // First, when errors go to Sentry: the invocation's scope (route template, function, its own breadcrumbs) must
        // wrap the error log of ExceptionHandlingMiddleware.
        if (context.Configuration.IsErrorReportingEnabled())
        {
            worker.UseMiddleware<SentryScopeMiddleware>();
        }

        worker.UseMiddleware<ExceptionHandlingMiddleware>();
        worker.UseMiddleware<TransportSecurityMiddleware>();

        // Before any credential or storage is read: the organization, project and view of a route are names (424-241).
        worker.UseMiddleware<RouteNameMiddleware>();
        worker.UseMiddleware<MachineAuthenticationMiddleware>();
        worker.UseMiddleware<BearerAuthenticationMiddleware>();

        // Right after the bearer middleware, which stores the delegation: the restriction ReadOnly refuses the changes of
        // a client app that may only read, before any role check.
        worker.UseMiddleware<ActorRestrictionMiddleware>();
    })
    .ConfigureAppConfiguration((context, configuration) =>
    {
        // Development only: user secrets override local.settings.json, whose values reach the worker as environment variables.
        if (context.HostingEnvironment.IsDevelopment())
        {
            configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);
        }

        // The API's own configuration from the platform, with OwnConfiguration__Enabled=true: only its sections (the
        // settings of the clients, and the exhibition, outside Development only with its organization and owner pinned in
        // the app settings), below every other source, and deferred, so the API never waits for its own answer.
        configuration.AddOwnConfiguration(context.HostingEnvironment);
    })
    .ConfigureServices((context, services) =>
    {
        // First: a Debug build (DEV_AUTH) skips the checks of users, so it starts only in Development and outside the hosting
        // platforms. Nothing of the API is registered for a refused build; the exception ends the worker before it connects to
        // the host, which logs its message (a logger is not wired yet).
        DevelopmentAuthenticationGuard.Ensure(context.HostingEnvironment);

        // The logger of the own configuration, and its first read once the host has started; nothing without the source.
        // Then what it takes and as whom, logged at the start.
        services.AddStorytellerConfiguration();
        services.AddOwnConfigurationLog(context.HostingEnvironment);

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

            // Before the enum converter: what decides who gets in or gets secrets is one name, not names joined by commas and ORed.
            options.JsonSerializerOptions.Converters.Add(new SingleNameEnumJsonConverter<AccountRole>());
            options.JsonSerializerOptions.Converters.Add(new SingleNameEnumJsonConverter<MachineScope>());
            options.JsonSerializerOptions.Converters.Add(new SingleNameEnumJsonConverter<MachineCredentialKind>());
            options.JsonSerializerOptions.Converters.Add(new SingleNameEnumJsonConverter<SecretDeliveryKind>());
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

        if (context.HostingEnvironment.IsDevelopment())
        {
            services.AddLogging(builder =>
            {
                builder.AddDebug();
            });
        }

        // Errors to Sentry next to Application Insights, only with a Sentry:Dsn (docs/Platform/Storyteller/error-reporting.md).
        services.AddErrorReporting(context.Configuration, context.HostingEnvironment);

        // Add persistant and logic layer
        services.AddCosmosDbAnnotations(context.Configuration, "cosmos");

        // ETag and If-None-Match on the configuration reads, and the dependency manifests that answer a resolved read with bindings without
        // evaluating it; ConditionalReads:EntityTagKey shares the tags over volatile bindings between instances.
        services.AddConditionalReads(context.Configuration);

        // The exhibition, the demo project a newcomer may join as a Reader (v1/access/exhibition): Exhibition:Organization,
        // Exhibition:Project and Exhibition:Owner, all three or none, or the organization and the owner pinned while the own
        // configuration names the project (refused while it is off).
        services.AddExhibition(context.Configuration, OwnConfigurationEntryPoint.IsEnabled(Environment.GetEnvironmentVariable));

        // The agreements a user accepts with the account (v1/access/agreements): Legal:CustomerLicenseVersion,
        // Legal:CustomerLicenseUrl, Legal:DataProcessingVersion and Legal:DataProcessingUrl, all four or none, and the
        // optional effective dates and Legal:PrivacyPolicyUrl.
        services.AddAgreements(context.Configuration);

        // What sform and the admin UI take from this deployment (GET internal/v1/clients/configuration, section Clients).
        services.AddClientsConfiguration(context.Configuration);

        // The build of the running API (GET v1/health/build): the commit of the assembly and the package's build.json.
        services.AddBuildInfo();

        // Key/value secrets: the Standard level wraps its data keys in the vault AzureKeyVaults:{KeyValues:Protection:Standard:VaultName};
        // without that vault only public pairs can be written.
        services.AddKeyVaultKeyProtection(context.Configuration, context.HostingEnvironment);

        // The usage counters and the aggregated binding reads of key/value pairs are written every minute.
        services.AddHostedService<KeyValueUsageFlushService>();

        // Export and import of configurations: jobs in Cosmos DB, archives and the queue in AzureWebJobsStorage
        services.AddViewTransfers(context.Configuration);
        services.AddAzureStorageViewTransfers(context.Configuration);

        // Add authentication by API keys
        services.AddApiKeyMachineAccess();
        // Add certificate-based machine authentication (must be after AddApiKeyMachineAccess)
        services.AddCertificateMachineAccess(context.Configuration);
        // The certificate authority of MachineAuth:Authority:Kind; outside development only KeyVault while certificates are on
        services.AddCertificateAuthority(context.Configuration, context.HostingEnvironment);

        // Federated machines: trusted issuers, the token exchange and Storyteller tokens (after AddCertificateMachineAccess,
        // whose router sends the Federated kind there; next to any ClientCredentials provider)
        services.AddFederatedMachineAccess(context.Configuration);

        // One user identity provider per deployment. A missing Auth:Provider keeps Entra ID.
        var authProvider = context.Configuration.GetSection(UserAuthenticationOptions.SectionName)["Provider"];

        if (string.IsNullOrWhiteSpace(authProvider)
            || authProvider.Equals(nameof(IdentityProviderKind.EntraId), StringComparison.OrdinalIgnoreCase))
        {
            services.AddEntraIdUserAuthentication(context.Configuration);
        }
        else if (authProvider.Equals(nameof(IdentityProviderKind.AuthKit), StringComparison.OrdinalIgnoreCase))
        {
            services.AddAuthKitUserAuthentication(context.Configuration);
        }
        else if (authProvider.Equals(nameof(IdentityProviderKind.Keycloak), StringComparison.OrdinalIgnoreCase))
        {
            // Users of the realm Auth:Keycloak:Issuer; Keycloak machines (the Keycloak section) are added below or not.
            services.AddKeycloakUserAuthentication(context.Configuration);
        }
        else
        {
            throw new InvalidOperationException($"Auth:Provider '{authProvider}' is not a known identity provider.");
        }

        // The user token exchange of actors such as the MCP server (Auth:TokenExchange, POST v1/access/token): after the
        // federation, whose issuer and signing keys it shares, and the user provider, which validates the subject tokens.
        services.AddUserTokenExchange(context.Configuration);

        // ClientCredentials machine access: at most one identity provider issues machine client
        // credentials, independently of the user provider. Projects opt in with the ClientCredentials policy.
        var authKitOptions = context.Configuration.GetSection($"{UserAuthenticationOptions.SectionName}:AuthKit").Get<AuthKitOptions>();

        if (authKitOptions?.HasMachineAccess() == true)
        {
            // AuthKit M2M applications. AuthKitDomain alone only describes the OpenAPI flows;
            // the machine organization opts in.
            services.AddAuthKitMachineAccess(context.Configuration);
        }

        // Or Entra ID app registrations (MachineAuth:AzureAd:TenantId, Auth:ClientId, Auth:AppRoles):
        // services.AddAzureAdMachineAccess(context.Configuration);
        // Or Keycloak confidential clients (Keycloak section):
        // services.AddKeycloakMachineAccess(context.Configuration);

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
                context.Configuration,
                context.HostingEnvironment)
            .AddKeyValueBindings();
    })
    .Build();

await host.RunAsync();
