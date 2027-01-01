using _42.Crumble;
using _42.Crumble.Playground.Examples;
using Orleans.Dashboard;
using Orleans.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.AddOrleansServiceDefaults();

builder.AddKeyedRedisClient("redis");
builder.AddAzureQueueServiceClient("queues");
builder.AddAzureBlobServiceClient("blobs");
builder.AddAzureTableServiceClient("tables");
builder.UseOrleans(siloBuilder =>
{
    siloBuilder.AddActivityPropagation();
    siloBuilder.AddDashboard();
});

var drop = builder.Configuration["Volumes:drop"]
    ?? throw new InvalidOperationException("The folder of the volume 'drop' is missing. The Aspire host gives it to the silos.");

// Without this Redis keeps an empty record for each message that failed once.
builder.Services.Configure<RedisStorageOptions>("Default", static options => options.DeleteStateOnClear = true);

builder.Services
    .AddCrumble()
    .AddCrumbs()

    // A volume in each store, so both have to be named. An application with only blobs calls AddBlobVolumes().
    .AddBlobVolume("default")
    .AddFileVolume("drop", drop)

    // it also stores everything that the crumbs get and return
    .AddTableJournal()
    .AddTimeEvents()
    .AddMessageEvents(static settings =>
    {
        // short times, so that a message that keeps failing is in the poison queue after about a minute
        settings.PoolingMaxInterval = TimeSpan.FromSeconds(5);
        settings.VisibilityTimeout = TimeSpan.FromSeconds(35);
        settings.MaxDequeueCount = 3;
    })
    .AddBlobVolumeEvents()
    .AddFileVolumeEvents()

    // Each store has settings of its own, and this is for all of them.
    .ConfigureAll<VolumePoolingSettings>(static settings =>
    {
        // the shortest interval of Orleans, to see something soon; the default is ten minutes
        settings.PoolingInterval = TimeSpan.FromMinutes(1);
        settings.SettlingTime = TimeSpan.FromSeconds(5);
    })

    // the same for the time events
    .Configure<TimeEventsSettings>(static settings => settings.SchedulingInterval = TimeSpan.FromMinutes(1));

var app = builder.Build();

// No authorization: a local playground only; chain .RequireAuthorization() anywhere else.
app.MapOrleansDashboard(routePrefix: "/dashboard");
app.UseHttpsRedirection();
app.MapDefaultEndpoints();

await app.RunAsync();
