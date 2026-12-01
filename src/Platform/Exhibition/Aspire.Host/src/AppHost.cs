using _42.Platform.Exhibition.Aspire.Host;

// The SPA's port is the origin that the services allow and that WorkOS staging must know for a sign-in. The ports of
// the services are those of their own launch profiles, and the SPA's .env.development names them too.
const int UiPort = 5183;
const int DirectorPort = 5360;
const int CadPort = 5361;
const int CrmPort = 5362;
const int HrPort = 5363;
const int SocialPort = 5364;

var builder = DistributedApplication.CreateBuilder(args);

// The stage, from appsettings.json: by default the view "stage" of the exhibition's project in the local platform of
// src/Platform/Aspire.Host, which runs apart from this host. Start it first.
var organization = StageSetting("Organization");
var project = StageSetting("Project");
var view = StageSetting("View");

// The API of the platform, /api included, from appsettings.json: the five services read and write it as machines, and
// the SPA calls it for the sign-in and the join.
var endpoint = builder.AddParameter("storyteller-endpoint")
    .WithDescription("The base URL of the Storyteller API, /api included. A local one is http://127.0.0.1:7071/api.");

// The admin UI, for the links of the SPA only.
var adminUrl = builder.AddParameter("admin-url")
    .WithDescription("The address of the admin UI, without a slash at its end. The SPA only links to it.");

var uiOrigin = $"http://localhost:{UiPort}";

// The Director plays the scenarios: it writes the stage as a machine with the write scopes and no restriction. WithView
// only prefixes the keys of WithStorytellerKey, so the Director gets its stage as its own settings. Open mode takes
// every caller as one visitor: a run needs no sign-in here, and the Director refuses the mode outside Development.
//
// The limits on runs are out of the way here. Open mode is for a developer, and in it every caller is the same one
// visitor: with the defaults the tenth run within an hour would close Start until the first of the ten is an hour
// old, and the twentieth run of one scenario would close that scenario for the rest of the day. The limits are tested
// in the Director's own tests. The wait between two starts stays.
var director = AddService<Projects.Director>("director", DirectorPort, "the writer, sform account machine create -w -k ApiKey")
    .WithEnvironment("Director__Stage__Organization", organization)
    .WithEnvironment("Director__Stage__Project", project)
    .WithEnvironment("Director__Stage__View", view)
    .WithEnvironment("Director__Visitors__Mode", "Open")
    .WithEnvironment("Director__Limits__RunsPerVisitorPerHour", "1000")
    .WithEnvironment("Director__Limits__RunsPerScenarioPerDay", "1000")
    .WithEnvironment("Director__Limits__RunsPerDay", "1000")
    .WithUrlForEndpoint("http", _ => new() { Url = "/api/scenarios", DisplayText = "Scenarios" })
    .WithUrlForEndpoint("http", _ => new() { Url = "/api/stage", DisplayText = "Stage" });

// The four applications, one per Solution. Each reads as its own machine, restricted to its Solution as in production:
// a restricted reader behaves differently from one that is not.
var cad = AddApplication<Projects.Apps_Cad>("cad", CadPort);
var crm = AddApplication<Projects.Apps_Crm>("crm", CrmPort);
var hr = AddApplication<Projects.Apps_Hr>("hr", HrPort);
var social = AddApplication<Projects.Apps_Social>("social", SocialPort);

// The SPA (ui/src): the Vite dev server, which prepares itself first (ExhibitionUiPreparation). Its addresses come
// from the resources above, and win over those of its .env.development. It starts last, so the first page finds every
// backend. Node 22.18 or newer must be on PATH.
builder.AddViteApp("exhibition-ui", "../../ui/src", "dev:aspire")
    .WithLocalPreparation(Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../../../Storyteller/sdk.typescript/src")))
    .WithEndpoint("http", http =>
    {
        http.Port = UiPort;
        http.TargetPort = UiPort;
        http.IsProxied = false;
    })
    .WithEnvironment("VITE_API_BASE_URL", endpoint)
    .WithEnvironment("VITE_ADMIN_URL", adminUrl)
    .WithEnvironment("VITE_DIRECTOR_URL", director.GetEndpoint("http"))
    .WithEnvironment("VITE_APP_CAD_URL", cad.GetEndpoint("http"))
    .WithEnvironment("VITE_APP_CRM_URL", crm.GetEndpoint("http"))
    .WithEnvironment("VITE_APP_HR_URL", hr.GetEndpoint("http"))
    .WithEnvironment("VITE_APP_SOCIAL_URL", social.GetEndpoint("http"))
    .WaitFor(director)
    .WaitFor(cad)
    .WaitFor(crm)
    .WaitFor(hr)
    .WaitFor(social)
    .WithHttpHealthCheck("/", endpointName: "http");

builder.Build().Run();

string StageSetting(string name)
{
    return builder.Configuration[$"Stage:{name}"] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"Stage:{name} is not set. appsettings.json of this host names the organization, the project and the view of the stage.");
}

// A service of the exhibition on its fixed port, with the machine it is. The port is not proxied: the process itself
// listens on it, so a service that is stopped in the dashboard can run under a debugger on the same port. Each machine
// is a Storyteller resource of its own with its own API key, from the user secrets of this host
// (Parameters:{name}-api-key); without a key the dashboard asks for it. The machine shows under its service in the
// dashboard, and the key among the parameters.
IResourceBuilder<ProjectResource> AddService<TProject>(string name, int port, string machineHint)
    where TProject : IProjectMetadata, new()
{
    var apiKey = builder.AddParameter($"{name}-api-key", secret: true)
        .WithDescription($"The API key of the machine of '{name}' in the project of the stage: {machineHint}.");

    var machine = builder.AddStoryteller($"storyteller-{name}", endpoint)
        .WithView(organization, project, view)
        .WithApiKey(apiKey);

    var service = builder.AddProject<TProject>(name)
        .WithEndpoint("http", http =>
        {
            http.Port = port;
            http.TargetPort = port;
            http.IsProxied = false;
        })
        .WithReference(machine)
        .WithEnvironment("Exhibition__Cors__AllowedOrigins__0", uiOrigin)

        // GET / reads nothing of the platform, so a service is healthy as soon as it answers, with or without it.
        .WithHttpHealthCheck("/", endpointName: "http");

    machine.WithParentRelationship(service);
    return service;
}

// An application reads the Solution of its name, and asks the Director whether a scenario is on stage.
IResourceBuilder<ProjectResource> AddApplication<TProject>(string solution, int port)
    where TProject : IProjectMetadata, new()
{
    return AddService<TProject>(solution, port, $"a reader of its Solution, sform account machine create -r -a rst.{solution} -k ApiKey")
        .WithStorytellerKey($"rst.{solution}")
        .WithEnvironment("Exhibition__Director__Url", director.GetEndpoint("http"))
        .WaitFor(director)
        .WithUrlForEndpoint("http", _ => new() { Url = "/api/tenants", DisplayText = "Tenants" });
}
