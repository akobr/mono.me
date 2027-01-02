# Events supported in crumble

There are three types of events, no more are needed. By combining them effectively, most problems and complex orchestrations can be solved.

## Time event

A time event is specified by a CRON expression. At the same time, it can have a specific time zone to make it even more customized. 

```csharp
[TimeEvent(
    "*/15 * * * *",
    TimeZone = "Central European Standard Time")]
[Crumb]
public void Timed(DateTime dueTime)
{
    Console.WriteLine($"Time based crumb was due at {dueTime} and started at {DateTime.UtcNow}, both in UTC.");
}
```

The crumb must have a single `DateTime` parameter. It is the time when the crumb was due, always in UTC, also when the event has a time zone. Without a time zone, the expression is in UTC too. Daylight saving is respected: a crumb of 8:00 runs at 8:00 local time in summer and in winter.

To run time events on Orleans, add their package to the application of your silos, and register them:

```powershell
dotnet add package 42.Crumble.Events.Time.Orleans
```

```csharp
builder.Services.AddCrumble().AddCrumbs().AddTimeEvents();
```

Good to know:

- **The schedule is checked every 10 minutes.** A crumb that is due at a full 10 minutes, such as 12:00 or 12:10, starts within seconds. Any other crumb starts up to 10 minutes later. You can make the interval shorter, down to one minute: `services.Configure<TimeEventsSettings>(s => s.SchedulingInterval = TimeSpan.FromMinutes(1))`.
- **Missed times are skipped.** When no silo is running, crumbs that are due are not run later. Only what was due in the last interval before the first check still runs.
- **Register the same crumbs on every silo.** One silo checks the schedule for the whole cluster, and it starts only the crumbs that it knows.
- **Runs can overlap.** The next run does not wait for the last one. Use `[Crumb(IsSingleAndSynchronized = true)]` for a crumb that must not run twice at the same time. If it can run for more than 2 hours, also raise `SiloMessagingOptions.MaxRequestProcessingTime` of Orleans above its longest run.

## Message event

Message events represent async communication on any of the supported channels. Multiple sources can be registered simultaneously, each with a unique key.

To register a crumb for a specific queue:

```csharp
[MessageEvent(QueueKey = "my-queue")]
[Crumb]
public void MessagedWithModel(MessageModel message)
{
    Console.WriteLine($"Message received: {message.MessageId}");
    Console.WriteLine(message.MessageText);
}
```

A crumb can receive a message in two different ways. The first is the example above, with a parameter of type `MessageModel`, which wraps the message ID and the body. The second option is just a string parameter that will contain the raw message.

On Orleans, the messages come from Azure Storage queues. The key is the name of the queue: 3 to 56 lower-case letters, digits and single hyphens. Without a key it is the queue `messages`. Turn the message events on in each silo, next to a `QueueServiceClient` and a default grain storage:

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddMessageEvents();
```

The grain storage keeps which crumbs are left for a message when some have failed. Turn on `DeleteStateOnClear` in its options if it is off by default, as in Redis and Azure Table storage. Otherwise an empty record stays there for each message that failed once.

What happens to a message:

- It is deleted when all the crumbs of its queue succeeded.
- When a crumb fails, the message comes again after 15 minutes (`VisibilityTimeout`). Only the crumbs that failed run again.
- After 5 deliveries (`MaxDequeueCount`) it goes to the queue `my-queue-poison`, where it stays until you take care of it. A message that could expire before it comes again goes there after its first failure.
- A crumb can get the same message twice, for example when a silo crashes. Write it so that a second run does no harm.
- A crumb has 30 seconds, the response timeout of Orleans. A crumb that takes longer counts as failed and runs again. For longer work, raise `SiloMessagingOptions.ResponseTimeout`, but mind that a silo receives the next messages of a queue only when the crumbs of the last ones have ended.

## Volume event

The concept of **volume** and its events serves as an abstraction of a data source. **A virtual source of entities.** It is optimized to work with a large number of entities, which can be structured in a tree-shaped folder hierarchy. 

Multiple sources can be registered simultaneously, each with a unique key. The path filter is configurable by the `PathFilter` property. Without a filter the crumb runs for every new entity.

```csharp
[VolumeEvent(
    VolumeKey = "my-volume",
    PathFilter = "folder/*.json")]
[Crumb]
public void Filed(string filePath)
{
    Console.WriteLine($"File received: {filePath}");
}
```

A crumb from a volume event must have a single string parameter, the path to the file/entity.

The filter is a glob over the whole path. `*` is any text without a `/`, and `**` any number of folders: `folder/**/*.json` finds the JSON files in the folder and in all folders below it. A part `*.*` is the same as `*`, so it also finds names without a dot. Upper and lower case differ.

On Orleans, a volume is a container of [Azure Blob Storage](#files-in-azure-blob-storage) or a [folder](#files-in-a-folder). Say in each silo where your volumes are, and turn their events on. An event without a key listens to the volume `default`. The silos also need a default grain storage and a reminder service.

The crumb gets the path, and an `IVolumeClient` opens the file, whatever store it is in. It works in the volume of the event:

```csharp
public class FileCrumbs(IVolumeClient volume)
{
    [VolumeEvent(VolumeKey = "my-volume", PathFilter = "folder/*.json")]
    [Crumb]
    public async Task Filed(string filePath)
    {
        var order = await volume.GetModel<Order>(filePath);
        // null when the file does not exist any more
    }
}
```

`GetContent` and `WriteContent` do the same with a stream, `WriteModel` writes a model as JSON, and `GetItems("folder/")` lists the paths of all files in a folder.

A crumb that should always use the same volume, or a folder of its own, takes an `IVolumeClient<TenantOrders>`. The context says where:

```csharp
public class TenantOrders(ICrumbExecutionContextProvider crumb) : IVolumeContext
{
    public string? VolumeKey => "orders";

    public string? RootPath => $"tenants/{crumb.GetExecutionContext().ContextKey}";
}
```

All paths of this client are below its `RootPath`, so the path of an event does not fit there. A context key that names a folder must not have a `/`, because the folder `tenants/a/x` is inside `tenants/a`.

### Files in Azure Blob Storage

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddBlobVolumes()
    .AddBlobVolumeEvents();
```

The key of a volume is the name of its container: 3 to 63 lower-case letters, digits and single hyphens. Create the containers yourself, and register a `BlobServiceClient`.

### Files in a folder

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddFileVolume("my-volume", "/mnt/data/my-volume")
    .AddFileVolumeEvents();
```

The folder is a full path, and you create it yourself. A new file starts its crumbs whether it was created there, moved, copied or unpacked from an archive.

- **Register a folder on a disk, and not its mount point.** On Linux the mount point of a disk that is not mounted is usually an empty folder. Use `/mnt/data/my-volume` and not `/mnt/data`: without the disk this folder is missing, so crumbs get an exception when they read or write files, and the files that are still the same start nothing when the disk comes back. Make sure that this folder exists only on the disk, and not below the empty mount point too.
- **If the volume has to be the mount point, mount the disk before the first start.** Otherwise all files of the disk are new later. Once your application knows the files, a disk that is away for a while starts nothing for the files that are still the same, as long as nobody writes into the empty folder.
- **Hide a file until it is complete.** When a program writes a file slowly, let it use a name that your filter does not match, such as `scan.pdf.tmp`, and rename the file at the end. Otherwise a crumb can start with half of the file. `WriteContent` and `WriteModel` of the `IVolumeClient` do this for you.
- **All silos must see the same files.** The path can differ from silo to silo. Network shares, such as NFS, SMB or Azure Files, have not been tested yet.
- **Mind the number of files.** The grain storage keeps 16 bytes for each file in the volume, in one entry. Azure Table storage takes about 40,000 files, and Redis or Blob Storage many more. Delete or move the files that you no longer need.
- **Some names are refused on every system**, because they don't work on all of them: for example names with a `:` or a `?`, with a dot or a space at the end, or `con.txt`. Such files start no crumb, and neither do files behind a link.
- **Let only programs that you trust write into the folder.** Your crumbs read what is in it, and a program that exchanges files and links at the right moment can lead them to a file outside.
- **Close a file before you replace it.** On Windows, a crumb cannot replace the file it has read while the stream is still open.

### Volumes in both stores

Name each volume, so that your application knows where it is:

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddBlobVolume("invoices")
    .AddFileVolume("scans", "/mnt/data/scans")
    .AddBlobVolumeEvents()
    .AddFileVolumeEvents();
```

A crumb that was not started by a volume, and does not say which one it needs, gets the volume `default`. So register a volume with this key too when you have such crumbs.

### Good to know about volumes

- **A new file starts its crumbs once.** Files that were in the volume before your application first started to check it are not new. Files that come while no silo is running start their crumbs afterwards.
- **Changed files count only for a synchronised crumb.** Use `[Crumb(IsSingleAndSynchronized = true)]` for a crumb that should also run when a file has changed.
- **The volume is checked every 10 minutes.** So a crumb starts up to 10 minutes and 30 seconds after its file has been created: a file younger than 30 seconds (`SettlingTime`) waits for the next check. In a very large volume it can be a little later, because the check itself takes time. You can make the interval shorter, down to one minute: `AddBlobVolumeEvents(s => s.PoolingInterval = TimeSpan.FromMinutes(1))`, and the same for `AddFileVolumeEvents`. Each store has its own settings.
- **A crumb that fails is not run again**, and the crumbs that still wait for their turn are lost when their silo crashes or the last silo stops. To lose as little as possible, let the crumb only send a message with the path, and do the work in a crumb with a [message event](#message-event). That crumb takes an `IVolumeClient` with a context that has the `VolumeKey` of the file, and `null` as its `RootPath`, because a message has only the path, and this path starts at the volume. When no file may ever be lost, the application that stores the file has to send the message itself, and to send it later when it stopped between the two.
- **A crumb can get the same file twice** in rare cases, for example when a silo crashes. Write it so that a second run does no harm.
- **Crumbs of all context keys see the same files.** When each tenant should see only its own, use a context with a `RootPath`, as above.
- **Register the same crumbs on every silo.** One silo checks a volume for the whole cluster, and it starts only the crumbs that it knows.

## Connect it to 2S platform

If you don't want to control the events from your code, and be able to configure them without changing and redeploying applications. I recommend connecting it to the [2S platform](/platform/introduction). That way, you have much more flexibility, and the entire ecosystem is fully configurable.