using _42.Platform.Storyteller.Api;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

// First, before anything uses a Regex: the default match timeout is infinite unless it is set, and Regex reads it once.
ProcessDefaults.Apply();

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication((context, worker) => ApiServices.AddMiddleware(worker, context.Configuration))
    .ConfigureAppConfiguration((context, configuration) =>
    {
        // Development only: user secrets override local.settings.json, whose values reach the worker as environment variables.
        if (context.HostingEnvironment.IsDevelopment())
        {
            configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);
        }
    })
    .ConfigureServices((context, services) => ApiServices.Add(services, context.Configuration, context.HostingEnvironment))
    .Build();

await host.RunAsync();
