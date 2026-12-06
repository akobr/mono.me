using System.Reflection;

using _42.Platform.Storyteller.Api.ChangeEvents;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.Transfers;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Core;
using Microsoft.Azure.Functions.Worker.Extensions.OpenApi;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Sentry;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The API's real service graph: the host of Program.cs (the worker with its middleware and the API's services, both from
// ApiServices) built with the checks of the container on, the options checked at start validated and the hosted services
// created, then every class with a [Function] method created as the worker creates it for an invocation (its activator,
// in the invocation's scope) and every middleware of the worker resolved in that scope. Fake settings: the clients of
// Cosmos DB, Storage, Key Vault, Event Grid and the host's gRPC channel connect lazily, so nothing here goes to the
// network. Sentry starts with the deployment's settings (a recording transport), hence the collection.
[Collection(SentrySdkCollection.Name)]
public class ApiServiceGraphTests
{
    private const string LocalCosmosEndpoint = "https://localhost:8081/";
    private const string DeploymentCosmosEndpoint = "https://prod-2s-cosmos.documents.azure.com:443/";
    private const string EventGridEndpoint = "https://prod-2s-events.swedencentral-1.eventgrid.azure.net/api/events";

    // A key of the right shape (base64 of 64 bytes), of no account.
    private static readonly string CosmosKey = Convert.ToBase64String(new byte[64]);

    // Each name is a profile (local: local.settings.json; deployment: functions.bicep) and what it adds.
    public static TheoryData<string> Configurations => new()
    {
        "local, change events off",
        "local, change events on",
        "local, change events on, Event Grid",
        "local, Entra ID",
        "local, Keycloak",
        "deployment, change events off",
        "deployment, change events on",
        "deployment, change events on, Event Grid",
    };

    [Theory]
    [MemberData(nameof(Configurations))]
    public async Task EveryFunctionClass_ResolvesFromTheRealGraph(string configuration)
    {
        var (settings, environment) = Settings(configuration);
        IServiceCollection? registrations = null;

        try
        {
            // Build validates every registration (ValidateOnBuild) and that no singleton holds a scoped service (ValidateScopes).
            using var host = BuildHost(settings, environment, services => registrations = services);
            var failures = new List<string>();

            // What the host does first at its start: it validates the options registered with ValidateOnStart (the change
            // events' among them) and creates its hosted services (the worker's, the usage flush, the start notices).
            Collect(failures, "the options validated at start", () => host.Services.GetRequiredService<IStartupValidator>().Validate());
            Collect(failures, "the hosted services", () => host.Services.GetServices<IHostedService>().ToList());

            await using var scope = host.Services.CreateAsyncScope();
            var context = new TestFunctionContext(scope.ServiceProvider);
            var activator = host.Services.GetRequiredService<IFunctionActivator>();

            foreach (var type in FunctionClasses())
            {
                Collect(failures, type.FullName!, () => activator.CreateInstance(type, context).ShouldNotBeNull());
            }

            var middleware = MiddlewareTypes(registrations.ShouldNotBeNull());

            foreach (var type in middleware)
            {
                Collect(failures, type.FullName!, () => scope.ServiceProvider.GetRequiredService(type));
            }

            failures.ShouldBeEmpty();

            // The worker adds its own (the HTTP proxying of ASP.NET Core); these are the API's.
            middleware.Where(type => type.Assembly == typeof(ApiServices).Assembly).ShouldBe(ExpectedMiddleware(settings), ignoreOrder: true);
        }
        finally
        {
            SentrySdk.Close();
        }
    }

    [Fact]
    public void FunctionClasses_AreFoundByReflection()
    {
        var classes = FunctionClasses();

        classes.ShouldContain(typeof(ChangeEventFunctions));
        classes.ShouldContain(typeof(ChangeEventDeliveryFunctions));
        classes.ShouldContain(typeof(ChangeEventsHttp));
        classes.ShouldContain(typeof(WebhooksHttp));
        classes.ShouldContain(typeof(AnnotationsHttp));
        classes.ShouldContain(typeof(ViewTransferFunctions));
        classes.ShouldContain(typeof(DefaultOpenApiHttpTrigger));
        classes.Count.ShouldBeGreaterThanOrEqualTo(29);
    }

    // The classes the worker activates: every class of the API with a [Function] method, and the OpenAPI extension's
    // trigger of the documents, which the API's IOpenApiTriggerFunction serves.
    private static IReadOnlyList<Type> FunctionClasses()
    {
        return new[] { typeof(ApiServices).Assembly, typeof(DefaultOpenApiHttpTrigger).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Any(method => method.IsDefined(typeof(FunctionAttribute), inherit: false)))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
    }

    // UseMiddleware<T> registers T as a singleton, which every invocation resolves from its scope.
    private static IReadOnlyList<Type> MiddlewareTypes(IServiceCollection services)
    {
        return services
            .Select(descriptor => descriptor.ServiceType)
            .Where(type => typeof(IFunctionsWorkerMiddleware).IsAssignableFrom(type))
            .Distinct()
            .ToList();
    }

    private static IReadOnlyList<Type> ExpectedMiddleware(IReadOnlyDictionary<string, string?> settings)
    {
        Type[] always =
        [
            typeof(ExceptionHandlingMiddleware),
            typeof(TransportSecurityMiddleware),
            typeof(MachineAuthenticationMiddleware),
            typeof(BearerAuthenticationMiddleware),
            typeof(ActorRestrictionMiddleware),
        ];

        return settings.ContainsKey("Sentry:Dsn") ? [typeof(SentryScopeMiddleware), .. always] : always;
    }

    private static void Collect(List<string> failures, string subject, Action resolve)
    {
        try
        {
            resolve();
        }
        catch (Exception exception)
        {
            failures.Add($"{subject}: {exception}");
        }
    }

    // As Program.cs builds it, with these settings in place of its configuration sources (environment variables, the
    // command line, user secrets), so nothing of the machine running the tests changes the graph.
    private static IHost BuildHost(IReadOnlyDictionary<string, string?> settings, string environment, Action<IServiceCollection> registered)
    {
        return new HostBuilder()
            .ConfigureFunctionsWebApplication((context, worker) =>
            {
                RunExtensionStartupCode(worker);
                ApiServices.AddMiddleware(worker, context.Configuration);
            })
            .UseEnvironment(environment)
            .ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();
                configuration.AddInMemoryCollection(settings);
            })
            .ConfigureServices((context, services) => ApiServices.Add(services, context.Configuration, context.HostingEnvironment))
            .ConfigureServices(services =>
            {
                // Sentry sends nothing from the tests (ErrorReportingHarness); after the API's own configuration of it.
                services.PostConfigure(ErrorReportingHarness.ConfigureForTests(new RecordingTransport()));
                registered(services);
            })
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = true;
                options.ValidateScopes = true;
            })
            .Build();
    }

    // What the worker does for the entry assembly before the app's own configuration: the startup code the SDK generates
    // into the API registers the extensions' services (the OpenAPI documents) and the generated function executor. The
    // entry assembly of the tests is the test runner, which has none.
    private static void RunExtensionStartupCode(IFunctionsWorkerApplicationBuilder worker)
    {
        var executor = typeof(ApiServices).Assembly.GetCustomAttribute<WorkerExtensionStartupCodeExecutorInfoAttribute>().ShouldNotBeNull();
        var startup = Activator.CreateInstance(executor.StartupCodeExecutorType).ShouldBeAssignableTo<WorkerExtensionStartup>().ShouldNotBeNull();
        startup.Configure(worker);
    }

    private static (Dictionary<string, string?> Settings, string Environment) Settings(string configuration)
    {
        var deployment = configuration.StartsWith("deployment", StringComparison.Ordinal);
        var settings = deployment ? DeploymentSettings() : LocalSettings();

        // What the Functions host gives the worker on its command line; the gRPC channel to it connects only at start.
        settings["Functions:Worker:HostEndpoint"] = "http://127.0.0.1:65000";
        settings["Functions:Worker:WorkerId"] = "00000000-0000-0000-0000-0000000000a1";
        settings["Functions:Worker:RequestId"] = "00000000-0000-0000-0000-0000000000a2";
        settings["Functions:Worker:GrpcMaxMessageLength"] = "2147483647";

        if (configuration.Contains("change events on", StringComparison.Ordinal))
        {
            settings["ChangeEvents:Enabled"] = "true";
        }

        if (configuration.EndsWith("Event Grid", StringComparison.Ordinal))
        {
            settings["ChangeEvents:EventGrid:Endpoint"] = EventGridEndpoint;
        }

        if (configuration.EndsWith("Entra ID", StringComparison.Ordinal))
        {
            settings.Remove("Auth:Provider");
            settings["Auth:ClientId"] = "00000000-0000-0000-0000-000000000002";
            settings["Auth:TenantId"] = "00000000-0000-0000-0000-000000000001";
        }

        if (configuration.EndsWith("Keycloak", StringComparison.Ordinal))
        {
            settings["Auth:Provider"] = "Keycloak";
            settings["Auth:Keycloak:Issuer"] = "http://localhost:8080/realms/storyteller";
            settings["Auth:Keycloak:Audience"] = "storyteller-api";
            settings["Auth:Keycloak:AllowedClientIds:0"] = "storyteller-admin";
        }

        // The deployment runs in Production, where a Debug build (DEV_AUTH) refuses to start: there it is Development.
        var environment = deployment && !HttpRequestDataExtensions.IsDevelopmentAuthentication
            ? Environments.Production
            : Environments.Development;
        return (settings, environment);
    }

    // local.settings.json, with fake values; the actor's secret hash stands for the developer's user secrets.
    private static Dictionary<string, string?> LocalSettings()
    {
        var cosmos = $"AccountEndpoint={LocalCosmosEndpoint};AccountKey={CosmosKey}";
        return new Dictionary<string, string?>
        {
            ["FUNCTIONS_WORKER_RUNTIME"] = "dotnet-isolated",
            ["AzureWebJobsStorage"] = "UseDevelopmentStorage=true",
            ["Auth:Provider"] = "AuthKit",
            ["Auth:AuthKit:ClientId"] = "client_01TESTS",
            ["Auth:AuthKit:Issuer"] = "https://tests-staging.authkit.app",
            ["Auth:TokenExchange:Enabled"] = "true",
            ["Auth:TokenExchange:Actors:0:Id"] = "mcp",
            ["Auth:TokenExchange:Actors:0:Authentication:ClientSecretHash"] = new string('a', 64),
            ["Auth:TokenExchange:Actors:0:SubjectAudiences:0"] = "https://localhost:7180/mcp",
            ["CosmosDb:Connection"] = cosmos,
            ["CosmosDb:ShouldAcceptAnyCertificate"] = "true",
            ["CosmosDbChanges"] = cosmos,
            ["AzureFunctionsJobHost:extensions:cosmosDB:connectionMode"] = "Gateway",
            ["ChangeEvents:Enabled"] = "false",
            ["AzureWebJobs.ProcessChangeRecords.Disabled"] = "true",
            ["MachineAuth:DefaultCredentialKind"] = "ApiKey",
            ["MachineAuth:CertificateHeaderName"] = "X-ARR-ClientCert",
            ["MachineAuth:IsCertificateHeaderFromClientAllowed"] = "true",
            ["MachineAuth:TrustDomain"] = "2s.platform",
            ["MachineAuth:Authority:Kind"] = "Cosmos",
        };
    }

    // The app settings of functions.bicep with every optional one set (vaults, the MCP actor, the exhibition, Sentry), with
    // fake values: storage and the change feed by the managed identity, the Cosmos DB key as the vault reference resolves.
    private static Dictionary<string, string?> DeploymentSettings()
    {
        const string identityClientId = "00000000-0000-0000-0000-00000000000c";
        const string vault = "https://prod-2s-kv.vault.azure.net/";
        return new Dictionary<string, string?>
        {
            ["FUNCTIONS_WORKER_RUNTIME"] = "dotnet-isolated",
            ["AZURE_CLIENT_ID"] = identityClientId,
            ["AzureWebJobsStorage:accountName"] = "prod2sstorage",
            ["AzureWebJobsStorage:credential"] = "managedidentity",
            ["AzureWebJobsStorage:clientId"] = identityClientId,
            ["CosmosDb:Connection"] = $"AccountEndpoint={DeploymentCosmosEndpoint};AccountKey={CosmosKey}",
            ["Auth:Provider"] = "AuthKit",
            ["Auth:AuthKit:Issuer"] = "https://auth.example.com",
            ["Auth:AuthKit:Audience"] = "2s-platform",
            ["Auth:AuthKit:DefaultUserScopes:0"] = "User.Impersonation",
            ["Auth:AuthKit:ClientId"] = "client_01TESTS",
            ["Auth:AuthKit:AuthKitDomain"] = "https://auth.example.com",
            ["MachineAuth:DefaultCredentialKind"] = "ApiKey",
            ["MachineAuth:IsCertificateHeaderFromClientAllowed"] = "false",
            ["MachineAuth:TrustDomain"] = "2s.platform",
            ["MachineAuth:Authority:Kind"] = "Cosmos",
            ["MachineAuth:Federation:PublicBaseUrl"] = "https://api.example.com/api",
            ["AzureKeyVaults:default"] = vault,
            ["AzureKeyVaults:premium"] = vault,
            ["KeyValues:Protection:Emulator"] = "false",
            ["KeyValues:Protection:Byok:ManagedIdentityClientId"] = identityClientId,
            ["Auth:TokenExchange:Enabled"] = "true",
            ["Auth:TokenExchange:Actors:0:Id"] = "mcp",
            ["Auth:TokenExchange:Actors:0:Authentication:WorkloadIdentity:Issuer"] = "https://sts.windows.net/00000000-0000-0000-0000-000000000001/",
            ["Auth:TokenExchange:Actors:0:Authentication:WorkloadIdentity:Subject"] = "00000000-0000-0000-0000-00000000000d",
            ["Auth:TokenExchange:Actors:0:Authentication:WorkloadIdentity:Audience"] = "api://storyteller-token-exchange",
            ["Auth:TokenExchange:Actors:0:SubjectAudiences:0"] = "https://mcp.example.com/mcp",
            ["Sentry:Dsn"] = ErrorReportingHarness.Dsn,
            ["Exhibition:Organization"] = "exhibit",
            ["Exhibition:Project"] = "demo",
            ["Exhibition:Owner"] = "user_01OWNER",
            ["CosmosDbChanges:accountEndpoint"] = DeploymentCosmosEndpoint,
            ["CosmosDbChanges:credential"] = "managedidentity",
            ["CosmosDbChanges:clientId"] = identityClientId,
            ["ChangeEvents:Enabled"] = "false",
            ["AzureWebJobs.ProcessChangeRecords.Disabled"] = "false",
        };
    }
}
