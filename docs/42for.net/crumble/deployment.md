# How to deploy and do infrastructure

There are many ways to run and host your event-driven jobs. It depends on whether you want to make it part of an existing .NET application or build it as an independent module in your ecosystem.

## Run it as part of a .NET application

There is a simple solution if you want to run it as part of your .NET application. Crumbs become background jobs of [TickerQ](https://tickerq.net/), inside the process of your application. There is no cluster and no server to set up. A good solution for a smaller application where it is fine for everything to run in the same place.

```powershell
# Source generator
dotnet add package 42.Crumble.SourceGenerator.TickerQ
# Runtime
dotnet add package 42.Crumble.Runtime.TickerQ
# Events, only those you use
dotnet add package 42.Crumble.Events.Time.TickerQ
dotnet add package 42.Crumble.Events.Message.AzureStorageQueue.TickerQ
dotnet add package 42.Crumble.Events.Volume.AzureStorageBlobs.TickerQ
# Volumes, if your crumbs read or write files with an IVolumeClient
dotnet add package 42.Crumble.Volume.AzureStorageBlobs
```

```csharp
using _42.Crumble;
using MyApplication.Crumbs; // the namespace of your crumbs, for AddCrumbs()
using TickerQ.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddTickerQ();
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddTimeEvents()
    .AddMessageEvents()
    .AddVolumeEvents();

var host = builder.Build();
host.UseTickerQ();
host.Run();
```

The [events](/crumble/events) page says what each event needs, such as a client of your storage account. Add `.AddBlobVolumes()` for the volumes.

Call `AddTickerQ()` before `AddCrumble()`, otherwise the application does not start. The order decides what stops first, and the crumbs have to end before TickerQ does.

::: warning The license of TickerQ
Crumble uses TickerQ **10.4.0**, the last version under an open-source license (MIT or Apache 2.0). Newer versions need a commercial license, so this runtime stays at 10.4.0, which gets no more updates, not even for security. If you add another package of TickerQ, such as its dashboard or its Entity Framework store, take version 10.4.0 of it too. A newer one does not work with this runtime: the restore fails with `NU1107`.
:::

### Move from Orleans

Your crumbs stay as they are. Change the packages, and replace the setup of the silo with the one above.

If your models have the attributes of Orleans, such as `[GenerateSerializer]` and `[Id]`, keep them and add the small package that contains them, `Microsoft.Orleans.Serialization.Abstractions`. Your files may also need `using Orleans;`, which the big package of Orleans adds to all of them. Delete the attributes only when every member with `[Id]` is public and has no `[JsonIgnore]`. The others arrive only because of their `[Id]`, and without it they are lost without an error.

A few models need a change or a converter, because their values travel as JSON here. Examples are a class without a public constructor, a sorted dictionary that is declared as `IDictionary`, or a member that is declared as `object` and holds a model. The call of the crumb fails then, and says why.

### Good to know

- **Run one instance of the application.** Two instances do not know about each other: each would run every time event and check every volume, and a synchronised crumb could run in both. Only the messages of a queue can be shared. An update that starts the new instance before the old one has ended makes two of them for this time. When you stop the old one first, time events that are due in between are skipped.
- **Never let two instances use the same database of TickerQ**, not even for the time of an update, and not when they only share a queue. One takes jobs of the other, and a call can then wait forever.
- **Waiting work is kept in memory.** When the application crashes, crumbs that run or wait are lost. This is also so when TickerQ has a database, because Crumble never runs a job of an earlier process. Use a [message event](/crumble/events#message-event) when the work must not be lost.
- **A stop waits for the crumbs**, for 30 seconds by default. Give them more time with `HostOptions.ShutdownTimeout`.
- **Inputs and outputs are copied as JSON.** When something would be lost on the way, the call fails and says what. A converter helps, or a change of the model: `services.Configure<TickerQCrumbSettings>(s => s.SerializerOptions.Converters.Add(...))`. For objects that refer to each other, set `ReferenceHandler.Preserve` there. It counts for all crumbs, and with it a constructor cannot take objects or lists, so records with them need `init` properties. Only private data and members with `[JsonIgnore]` are lost without an error, when they have no `[Id]` of Orleans. So is what a query of your own, an `IQueryable<T>`, has besides its items.
- **A call has no time limit.** On Orleans it ends after 30 seconds by default.
- **A synchronised crumb cannot call itself**, not even through other crumbs. Such a call fails at once, because it would wait for itself. Start the crumb with `StartCrumbAsync` instead.
- **Many starts of one crumb wait for each other.** As many run at once as the computer has processors. Change it with `TickerQCrumbSettings.MaxRunningStarts`.
- **A crumb that blocks holds a thread of your application.** If you call hundreds of such crumbs at once, raise `ThreadPoolMinThreads` in your project, or let them return a `Task`.
- **The dashboard of TickerQ shows the crumbs that run or wait.** You can neither start nor stop a crumb from there: Cancel has no effect, and a crumb whose job you delete still runs. When you stop TickerQ in the dashboard, calls of crumbs fail and no event starts one, until you start it again.

## Native serverless approach in Azure

Another attractive option is to run serverless Azure Functions and trigger the jobs there. This is definitely a great option and can be good for your wallet, as well.

```powershell
# Source generator
dotnet add package 42.Crumble.SourceGenerator.AzureFunctionsWorker
# Runtime
dotnet add package 42.Crumble.Runtime.AzureFunctionsWorker
```

::: warning
These packages do not exist yet, they are planned.

Even though the Azure serverless platform is interesting, there are many drawbacks. It is difficult to split deliverables, handle service plans, and scale properly. At the same time, there are many technical limitations, and some basic features are treated as premium, e.g., a static IP address.
:::

## Pure distributed system with Orleans

The most advanced and flexible solution is to run a cluster. That is what I recommend, to manage a centralized Orleans framework cluster where you can place all your event-driven jobs across all your products, with simple, infinite scaling.

```powershell
# Source generator
dotnet add package 42.Crumble.SourceGenerator.Orleans
# Runtime
dotnet add package 42.Crumble.Runtime.Orleans
# Time events
dotnet add package 42.Crumble.Events.Time.Orleans
```

Crumbs and their grains can live in one project, together with your own Orleans types. Input and output types of crumbs need `[GenerateSerializer]`, and the build warns about those that do not have it.