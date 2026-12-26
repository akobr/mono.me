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

// the queues of the message actions in the examples: the trigger creates only poison queues
var messages = storage.AddQueue("messages");
var failingMessages = storage.AddQueue("failing-messages");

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
    .WaitFor(redis)
    .WaitFor(messages)
    .WaitFor(failingMessages)
    .WithReplicas(3) // additional instances of silos, can be commented out
    .WithOpenOrleansDashboardCommand()
    .WithExternalHttpEndpoints();

var testing = builder
    .AddProject<Projects.Development>("development")
    .ExcludeFromManifest()
    .WithReference(orleans.AsClient())
    .WithReference(queues)
    .WaitFor(redis)
    .WaitFor(messages)
    .WaitFor(failingMessages)
    .WithExternalHttpEndpoints();

await builder.Build().RunAsync();
