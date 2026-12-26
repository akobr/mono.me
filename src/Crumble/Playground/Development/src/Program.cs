using _42.Crumble;
using _42.Crumble.Playground.Examples;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;

var builder = WebApplication.CreateBuilder(args);

builder.AddOrleansServiceDefaults();
builder.AddKeyedRedisClient("redis");
builder.AddAzureQueueServiceClient("queues");
builder.AddAzureBlobServiceClient("blobs");
builder.UseOrleansClient(builder =>
{
    builder.AddActivityPropagation();
});

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Create any development endpoints here
app.MapGet("/dev", () =>
{
    var factory = app.Services.GetRequiredService<IGrainFactory>();
    var grain = factory.GetGrain<IChainedCrumbsFirstGrain>("default");
    return grain.ExecuteCrumb();
});

// The body of the request is the message. One crumb of the second queue always fails.
app.MapPost("/dev/messages", (HttpRequest request, QueueServiceClient queues) => Send(request, queues, "messages"));
app.MapPost("/dev/messages/failing", (HttpRequest request, QueueServiceClient queues) => Send(request, queues, "failing-messages"));

// The body of the request is a new file in the volume. Its crumb starts within about a minute.
app.MapPost("/dev/files/{**path}", async (string path, HttpRequest request, BlobServiceClient blobs) =>
{
    await blobs.GetBlobContainerClient("default").GetBlobClient(path).UploadAsync(request.Body, overwrite: true);
    return path;
});

await app.RunAsync();

static async Task<string> Send(HttpRequest request, QueueServiceClient queues, string queue)
{
    using var reader = new StreamReader(request.Body);
    var sent = await queues.GetQueueClient(queue).SendMessageAsync(await reader.ReadToEndAsync());
    return sent.Value.MessageId;
}
