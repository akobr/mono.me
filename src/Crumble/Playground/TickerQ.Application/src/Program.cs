using _42.Crumble;
using _42.Crumble.OpenTelemetry;
using _42.Crumble.Playground.Examples;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TickerQ.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults(
    [static metrics => metrics.AddCrumbleMetrics()],
    [static traces => traces.AddCrumbleTracing()]);

// the requests to the storage would hide what the crumbs print
builder.Logging.AddFilter("Azure", LogLevel.Error);

builder.AddAzureQueueServiceClient("queues");
builder.AddAzureBlobServiceClient("blobs");
builder.AddAzureTableServiceClient("tables");

// The jobs are in memory. The order matters: the crumbs have to end before TickerQ stops.
builder.Services.AddTickerQ();

builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddBlobVolumes()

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
    .AddVolumeEvents(static settings =>
    {
        // to see something soon; the default is ten minutes
        settings.PoolingInterval = TimeSpan.FromSeconds(15);
        settings.SettlingTime = TimeSpan.FromSeconds(5);
    });

using var host = builder.Build();
host.UseTickerQ();
await host.StartAsync();

// A call from outside of a crumb. The first crumb calls the second one, so these are two jobs.
Console.WriteLine(await host.Services.GetRequiredService<IChainedCrumbsExecutor>().First());

// A call by the key. This crumb calls two others with a model.
await host.Services.GetRequiredService<IFlowClient>().ExecuteCrumbAsync(CrumbKeys.Orchestrator.Orchestrate);

// What others do in real life: they send a message, and put a file into the volume.
await host.Services.GetRequiredService<QueueServiceClient>().GetQueueClient("messages").SendMessageAsync("Hello from the queue.");
await host.Services.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("default")
    .UploadBlobAsync($"{Guid.NewGuid()}.txt", BinaryData.FromString("Hello from the volume."));

await host.WaitForShutdownAsync();
