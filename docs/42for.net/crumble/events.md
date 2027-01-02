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

To run time events, add their package to the application that runs the crumbs, on Orleans to your silos, and register them:

```powershell
# on Orleans
dotnet add package 42.Crumble.Events.Time.Orleans
# on TickerQ
dotnet add package 42.Crumble.Events.Time.TickerQ
```

```csharp
builder.Services.AddCrumble().AddCrumbs().AddTimeEvents();
```

**Runs can overlap.** The next run does not wait for the last one. Use `[Crumb(IsSingleAndSynchronized = true)]` for a crumb that must not run twice at the same time.

Good to know on Orleans:

- **The schedule is checked every 10 minutes.** A crumb that is due at a full 10 minutes, such as 12:00 or 12:10, starts within seconds. Any other crumb starts up to 10 minutes later. You can make the interval shorter, down to one minute: `services.Configure<TimeEventsSettings>(s => s.SchedulingInterval = TimeSpan.FromMinutes(1))`.
- **Missed times are skipped.** When no silo is running, crumbs that are due are not run later. Only what was due in the last interval before the first check still runs.
- **Register the same crumbs on every silo.** One silo checks the schedule for the whole cluster, and it starts only the crumbs that it knows.
- **Long runs of a synchronised crumb need a setting.** If it can run for more than 2 hours, raise `SiloMessagingOptions.MaxRequestProcessingTime` above its longest run.

Good to know on TickerQ:

- **A crumb starts on time**, and not at the next check of a schedule.
- **Missed times are skipped.** What is due while the application does not run is not run later. When only the computer was asleep, what was due in the last 10 minutes still runs.
- **The events are not in the dashboard of TickerQ**, only the crumbs that they start.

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

The messages come from Azure Storage queues. The key is the name of the queue: 3 to 56 lower-case letters, digits and single hyphens. Without a key it is the queue `messages`. Create the queue yourself. Turn the message events on in the application that runs the crumbs, on Orleans in each silo, next to a `QueueServiceClient`:

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddMessageEvents();
```

On Orleans, a silo also needs a default grain storage. It keeps which crumbs are left for a message when some have failed. Turn on `DeleteStateOnClear` in its options if it is off by default, as in Redis and Azure Table storage. Otherwise an empty record stays there for each message that failed once.

What happens to a message:

- It is deleted when all the crumbs of its queue succeeded.
- When a crumb fails, the message comes again after 15 minutes (`VisibilityTimeout`). Only the crumbs that failed run again.
- After 5 deliveries (`MaxDequeueCount`) it goes to the queue `my-queue-poison`, where it stays until you take care of it. A message that could expire before it comes again goes there after its first failure.
- A crumb can get the same message twice, for example when your application crashes. Write it so that a second run does no harm.
- The next messages of a queue are received only when the crumbs of the last ones have ended.
- On Orleans, a crumb has 30 seconds, the response timeout. A crumb that takes longer counts as failed and runs again. For longer work, raise `SiloMessagingOptions.ResponseTimeout`.
- On TickerQ, a crumb has the 15 minutes of `VisibilityTimeout`, and its wait for its turn counts too when it is synchronised. A crumb that has begun goes on after that, but it counts as failed and runs again, maybe at the same time if it is not synchronised. For longer work, raise it: `AddMessageEvents(s => s.VisibilityTimeout = TimeSpan.FromHours(1))`. Which crumbs of a message are left is kept in memory, so after a restart of the application all of them run again, and so they can when another instance shares the queue.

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

A volume is a container of Azure Blob Storage, and its key is the name of the container: 3 to 63 lower-case letters, digits and single hyphens. Without a key it is the container `default`. Create the container yourself, and turn the volume events on in the application that runs the crumbs, next to a `BlobServiceClient`. On Orleans this is each silo, which also needs a default grain storage and a reminder service.

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddVolumeEvents();
```

The crumb gets the path, and an `IVolumeClient` opens the file. It works in the volume of the event:

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddVolumeEvents()
    .AddBlobVolumes();
```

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

Good to know:

- **A new file starts its crumbs once.** Files that were in the volume before your application first started to check it are not new. Files that come while your application is not running start their crumbs afterwards.
- **Changed files count only for a synchronised crumb.** Use `[Crumb(IsSingleAndSynchronized = true)]` for a crumb that should also run when a file has changed.
- **The volume is checked every 10 minutes.** So a crumb starts up to 10 minutes and 30 seconds after its file has been created: a file younger than 30 seconds (`SettlingTime`) waits for the next check. In a very large volume it can be a little later, because the check itself takes time. You can make the interval shorter, on Orleans down to one minute: `AddVolumeEvents(s => s.PoolingInterval = TimeSpan.FromMinutes(1))`.
- **A crumb that fails is not run again**, and the crumbs that still wait for their turn are lost when the application crashes, or on Orleans when their silo crashes or the last silo stops. To lose as little as possible, let the crumb only send a message with the path, and do the work in a crumb with a [message event](#message-event). That crumb takes an `IVolumeClient` with a context that has the `VolumeKey` of the file, and `null` as its `RootPath`, because a message has only the path, and this path starts at the volume. When no file may ever be lost, the application that stores the file has to send the message itself, and to send it later when it stopped between the two.
- **A crumb can get the same file twice** in rare cases, for example when the application crashes. Write it so that a second run does no harm.
- **Crumbs of all context keys see the same files.** When each tenant should see only its own, use a context with a `RootPath`, as above.
- **On Orleans, register the same crumbs on every silo.** One silo checks a volume for the whole cluster, and it starts only the crumbs that it knows.
- **On TickerQ, a small file remembers the last check** of each volume. It is in the container `crumble-volume-events` of the same storage account, under the name of your application, so the application needs the right to read and write there, and to create this container when it is missing. Without them the crumbs of a volume do not start, or only some of them, and these again after each restart. A warning in the log names the container.

## Connect it to 2S platform

If you don't want to control the events from your code, and be able to configure them without changing and redeploying applications. I recommend connecting it to the [2S platform](/platform/introduction). That way, you have much more flexibility, and the entire ecosystem is fully configurable.