using _42.Crumble.Playground.Aspire.Host;

var builder = DistributedApplication.CreateBuilder(args);

var redis = builder
    .AddRedis("redis")
    .WithRedisInsight(b => b
        .WithLifetime(ContainerLifetime.Persistent)
        .WithHostPort(42150));

var storage = builder
    .AddAzureStorage("storage")
    .RunAsEmulator();
var queues = storage.AddQueues("queues");
var blobs = storage.AddBlobs("blobs");
var tables = storage.AddTables("tables");

// the queues of the message events in the examples: the silo creates only poison queues
var messages = storage.AddQueue("messages");
var failingMessages = storage.AddQueue("failing-messages");

// the volume of the volume event in the examples, which names none; the silo does not create its container
var files = storage.AddBlobContainer("files", blobContainerName: "default");

var orleans = builder
    .AddOrleans("orleans")
    .WithClustering(redis)
    .WithGrainStorage("Default", redis)
    .WithGrainStorage("PubSubStore", redis)
    .WithReminders(redis)
    .WithMemoryStreaming("Default");

var silos = builder
    .AddProject<Projects.Orleans_Silo>("silo")
    .WithReference(orleans)
    .WithReference(queues)
    .WithReference(blobs)
    .WithReference(tables)
    .WaitFor(redis)
    .WaitFor(messages)
    .WaitFor(failingMessages)
    .WaitFor(files)
    .WithReplicas(3) // additional instances of silos, can be commented out
    .WithOpenOrleansDashboardCommand()
    .WithExternalHttpEndpoints();

var testing = builder
    .AddProject<Projects.Development>("development")
    .ExcludeFromManifest()
    .WithReference(orleans.AsClient())
    .WithReference(queues)
    .WithReference(blobs)
    .WithReference(tables)
    .WaitFor(redis)
    .WaitFor(messages)
    .WaitFor(failingMessages)
    .WaitFor(files)
    .WithExternalHttpEndpoints();

await builder.Build().RunAsync();
