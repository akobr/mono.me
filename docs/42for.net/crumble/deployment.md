# How to deploy and do infrastructure

There are many ways to run and host your event-driven jobs. It depends on whether you want to make it part of an existing .NET application or build it as an independent module in your ecosystem.

## Run it as part of a .NET application

There is a simple solution if you want to run it as part of your .NET application. For this reason, there is a variant that generates crumbs as background jobs part of [TickerQ](https://tickerq.net/). A good solution for a smaller application where it is fine for everything to run in the same place.

```powershell
# Source generator
dotnet add package 42.Crumble.SourceGenerator.TickerQ
# Runtime
dotnet add package 42.Crumble.Runtime.TickerQ
```

## Native serverless approach in Azure

Another attractive option is to run serverless Azure Functions and trigger the jobs there. This is definitely a great option and can be good for your wallet, as well.

```powershell
# Source generator
dotnet add package 42.Crumble.SourceGenerator.AzureFunctionsWorker
# Runtime
dotnet add package 42.Crumble.Runtime.AzureFunctionsWorker
```

::: warning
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
# Message events
dotnet add package 42.Crumble.Events.Message.AzureStorageQueue.Orleans
# Volumes in Azure Blob Storage, and their events
dotnet add package 42.Crumble.Volume.AzureStorageBlobs
dotnet add package 42.Crumble.Events.Volume.AzureStorageBlobs.Orleans
# Volumes in folders, and their events
dotnet add package 42.Crumble.Volume.FileSystem
dotnet add package 42.Crumble.Events.Volume.FileSystem.Orleans
```

A [volume in a folder](/crumble/events#files-in-a-folder) is good for a single server, for local development, and for a cluster whose servers all mount the same disk. Network shares, such as NFS, SMB or Azure Files, have not been tested yet. All silos must see the same files there, because one silo finds a new file, and its crumb runs on any of them. When each silo has a disk of its own, use Azure Blob Storage.

Crumbs and their grains can live in one project, together with your own Orleans types. Input and output types of crumbs need `[GenerateSerializer]`, and the build warns about those that do not have it.