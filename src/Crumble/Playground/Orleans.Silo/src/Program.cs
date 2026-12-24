using _42.Crumble;
using _42.Crumble.Playground.Examples;
using Orleans.Dashboard;
using Orleans.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.AddOrleansServiceDefaults();

builder.AddKeyedRedisClient("redis");
builder.AddAzureQueueServiceClient("queues");
builder.UseOrleans(siloBuilder =>
{
    siloBuilder.AddActivityPropagation();
    siloBuilder.AddDashboard();
});

// Without this Redis keeps an empty record for each message that failed once.
builder.Services.Configure<RedisStorageOptions>("Default", static options => options.DeleteStateOnClear = true);

builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddMessageActions(static settings =>
    {
        // short times, so that a message that keeps failing is in the poison queue after about a minute
        settings.PoolingMaxInterval = TimeSpan.FromSeconds(5);
        settings.VisibilityTimeout = TimeSpan.FromSeconds(35);
        settings.MaxDequeueCount = 3;
    });

var app = builder.Build();

// No authorization: a local playground only; chain .RequireAuthorization() anywhere else.
app.MapOrleansDashboard(routePrefix: "/dashboard");
app.UseHttpsRedirection();
app.MapDefaultEndpoints();

await app.RunAsync();
