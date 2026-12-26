# Finish the blob volume client

Issue [424-197](https://linear.app/424fun/issue/424-197/finish-the-blob-volume-client), road map 1.0: "polish solution for Orleans". It is step 1 of milestone 4 in [planning.md](../planning.md). The volume on a file system (424-482) comes after it and takes over the rules that are decided here.

## Problem

A crumb that takes an `IVolumeClient` gets one that does nothing: it reads an empty stream, drops what is written and lists no entity, without an error. The client for Azure Blob Storage exists, but

- nothing can register it,
- it cannot read or write models,
- its paths are not the ones that a volume trigger or its own listing gives, and
- it returns an empty stream for a blob that does not exist, so a crumb cannot tell a missing blob from an empty one.

A crumb that was started by a trigger with a `VolumeKey` has one more problem. It gets only the path, so nothing knows in which container the blob is.

## Questions from the issue

| Question | Answer |
|---|---|
| How does the crumb's context key map to a path? | **It does not.** A path is the name of the blob in its container, for every context key. An application that wants a folder for each key says so in a volume context (section 5) |
| How does a crumb notice that a blob does not exist? | **`GetContent` returns `null`**, as `GetModel` already does by its signature. A missing container is an exception |

**Why the context key is not a prefix.** With one, a path would be right only for the crumbs of one key. A trigger starts its crumb under the key `default`, and that crumb often passes the path on to a crumb under the key of a tenant. With a prefix that crumb would look in another folder and find nothing, or write to a place where nobody looks. Without it, a path means the same for every context key.

The price: crumbs of different keys see the same blobs. Who needs them apart has to ask for it, and the documentation says so.

**Why `null` and not an exception.** The compiler warns about code that forgets the case, `GetModel` has the same rule, and a second method such as `Exists` would cost a call and could be wrong a moment later. The interface changes from `Task<Stream>` to `Task<Stream?>`. No package has been published, so this breaks nobody.

## Current State

From the code at `579e21250`.

| What | Where in `src/Crumble/` |
|---|---|
| `AddCrumble()` registers the null factory, and a transient `IVolumeClient` for the context of the running crumb. `IVolumeClient<TContext>` is not registered | `Runtime.Orleans/src/EntryPoint.cs:48` |
| The factory gets the context of the crumb, which has the context key, flags and properties, and no volume. It has a second, generic method for the typed client | `Runtime.Core/src/Volume/IVolumeClientFactory.cs` |
| `GetModel` and `WriteModel` throw | `Volume.AzureStorageBlobs/src/BlobVolumeClient.cs:35` |
| `GetBlobName` puts `{RootPath}/{SubPath}/` before each path, also when both are missing: `in/a.txt` becomes `//in/a.txt`. A path with a `/` at the beginning goes below the `RootPath` only | `BlobVolumeClient.cs:57` |
| `GetItems` lists with that prefix, and returns the full names | `BlobVolumeClient.cs:47` |
| The trigger gives the crumb the name of the blob. The volume key is only on the span, in the metric and in the log | `Actions.Volume.AzureStorageBlobs.Orleans/src/VolumeActionPoolingGrain.cs:328` |
| The trigger refuses a volume key that cannot be the name of a container | `Actions.Volume.AzureStorageBlobs.Orleans/src/Volumes.cs:36` |
| Properties of the execution context travel in the Orleans request context to a crumb that is started, and to all crumbs that it calls | `Runtime.Orleans/src/Execution/OrleansCrumbExecutionContext.cs` |

### Which blob a name opens

`Azure.Storage.Blobs` 12.30.1, run against Azurite 3.35.0, and for the rows marked with **Azure** against public containers of the real service.

| Name | Blob that is opened | Does `BlobClient.Name` show it? |
|---|---|---|
| `/in/a.txt`, `in/a/` | `in/a.txt`, `in/a`. The SDK trims slashes at both ends, unless the application sets `BlobClientOptions.TrimBlobNameSlashes = false` | Yes |
| `in/../b`, `./c` | `b`, `c`. The URL is normalised | Yes |
| `../other/x` | `x` in the container `other`. **The path leaves its container** | Yes |
| `..\other\x` | **Azure:** the same. The service takes `\` for `/`, after the SDK is done. Azurite does not | **No** |
| `in/a.txt.` | **Azure:** `in/a.txt`. The service drops dots at the end of a part. Azurite does not | **No** |
| `in//a.txt`, `a%2e`, `č#?` | The same name | |

- So `GetContent("in/a.txt")` works today by accident: the SDK repairs `//in/a.txt`. A listing has no such repair, so `GetItems("in/")` finds nothing, and with a `RootPath` nothing fits.
- A missing blob and a missing container are both `404`, with the error codes `BlobNotFound` and `ContainerNotFound`, also when only the properties are asked for.
- In an account with a hierarchical namespace (**Azure**) a folder opens as an empty blob. It has the metadata `hdi_isfolder`, which the trigger already looks at.
- Behind a host name and a port that the SDK does not know, such as `http://host.docker.internal:41000/devstoreaccount1`, it takes the account in the URL for the container. A listing then works, but a blob is looked up in the wrong container. `BlobContainerClient.Name` shows this.

## Proposed Changes

### 1. The rules of a volume

They are for every store, so they are written on `IVolumeClient` and `IVolumeContext` in `Volume.Abstractions`.

**Paths**

- A path is the name of an entity in the volume, with `/` between its parts: `in/2026/a.txt`. It is taken as it is, so each path that a trigger or a listing gives opens its own entity.
- A volume context can have a `RootPath`. Then all paths are below that folder, and results of `GetItems` too.
- `GetItems(path)` returns the paths of all entities that **start with this text**, in all folders below. `in/` is a folder, `in` also finds `inbox/a.txt`, and an empty text finds everything.
- A path that would lead somewhere else is an `ArgumentException`, in all five methods: one with a `\`, or with a part that ends with a `.`, such as `..`. In `GetItems` the last part may, because it is only the beginning of a name.

**The rest**

- `GetContent` and `GetModel` give `null` (the default of the type) only for an entity that does not exist. Everything else is an exception, also a volume that does not exist.
- The content can seek. It is of one version: when the entity changes before the crumb has read it to the end, reading fails.
- `WriteContent` writes from the current position of the stream, and replaces an entity.
- A model is JSON. A model that is `null` is an `ArgumentNullException`, because nobody could tell it from a missing one.

**`IVolumeContext.SubPath` goes.** A path below it needs a second form to step out of it, today the `/` at the beginning. But a blob can have a name with a `/` there, and the client cannot tell the two apart: with the blobs `x` and `/x`, the path `/x` of a listing would open `x`. Nothing uses `SubPath`, and a `RootPath` can have several parts.

`VolumePaths` in `Runtime.Core` turns a path into a name and back, and has the rule for refused paths. So the next store has the same.

```text
RootPath = "tenants/a"

"1.pdf"      → tenants/a/1.pdf
"/1.pdf"     → tenants/a//1.pdf          (another blob, and its own path in a listing)
"in/"        → listing of tenants/a/in/
""           → listing of tenants/a/     (never tenants/ab/)
"../b/1.pdf" → ArgumentException
```

### 2. The factory

`IVolumeClientFactory` is what a store implements. It gets one method in place of two:

```csharp
IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null);
```

With the generic one, every store would have to create the volume context, repeat the choice of the volume (section 5) and bring a second class for the typed client. A map from volume keys to stores (424-482) would even create each context twice. Now `AddCrumble()` does this once for all stores.

**Without a store**, a crumb that takes a volume client gets an exception that says which call is missing. Until now it would lose what it writes, and with the rule above it would take every entity for a missing one. For a file that starts its crumb only once, that is a lost file. `NullVolumeClientFactory` stays for an application that registers it on purpose.

### 3. `BlobVolumeClient`

It is no longer generic.

| Member | Behaviour |
|---|---|
| `GetContent` | One `OpenReadAsync`, without the call to `ExistsAsync` before it. `null` for the error code `BlobNotFound`, and for a folder of a hierarchical namespace. Only an empty blob costs a second call, for its metadata |
| `WriteContent` | As today: an upload that overwrites |
| `GetModel` | One download, read as a stream with `System.Text.Json`, so a byte order mark does no harm. For a value type use `GetModel<int?>`. A blob that is not JSON is a `JsonException` |
| `WriteModel` | Serialised in memory first and then uploaded, with the content type `application/json`. So a model that cannot be serialised leaves the old blob as it was |
| `GetItems` | All pages. It skips folders, as the trigger does |

- For the methods that open one blob, the client also compares `BlobClient.Name` with the name that it asked for, and refuses the path when they differ. This finds what the SDK changes and the common rule does not know: slashes at the ends.
- No member creates a container.
- The check for a folder and the rule for the name of a container are the ones of the trigger. They move into `Volume.AzureStorageBlobs`, and the project of the trigger references it.

### 4. `AddBlobVolumes()`

```csharp
builder.Services.AddCrumble().AddCrumbs().AddBlobVolumes();

public static IServiceCollection AddBlobVolumes(this IServiceCollection @this, Action<VolumeSettings>? configure = null)
```

- It registers `BlobVolumeClientFactory` as the store, before or after `AddCrumble()`. All volumes of the application are then containers of its `BlobServiceClient`, the same one that the trigger needs.
- `VolumeSettings.SerializerOptions` in `Runtime.Core` has the options for models, by default `JsonSerializerDefaults.Web`: names in camel case, and reading ignores the case. It is not a setting of blobs, so that a crumb writes the same JSON into every store. With the options of a `JsonSerializerContext`, models need no reflection (424-440).
- A volume key that cannot be the name of a container is an `InvalidOperationException` when the crumb is created, as it is for a trigger when the silo starts. The same goes for an endpoint that the SDK reads wrongly.

The name is in the plural, because the call is for all volumes. An `AddBlobVolume("invoices")` for a single one can come with the second store.

### 5. Which volume, and `IVolumeClient<TContext>`

A client works in the first of these volumes that is not `null`:

1. the `VolumeKey` of its volume context,
2. the volume that started the chain of crumbs,
3. `default`.

**The volume that started the chain.** The trigger puts its volume key into a property of the execution context, `#Crumble.Exec.VolumeKey`, before it starts a crumb. The journal already reads properties with such names. The property travels along a chain of crumbs like all others, and so does the path that a crumb passes on. It does not travel with a message that goes through a queue.

`VolumeKeys` in `Runtime.Core` has the key `default`, the name of the property, and `GetVolumeKey()` for these three steps. The trigger uses it too.

**A crumb that needs a certain volume or folder** takes `IVolumeClient<TContext>`, which `AddCrumble()` now registers for every context:

```csharp
public class TenantInvoices(ICrumbExecutionContextProvider crumb) : IVolumeContext
{
    public string? VolumeKey => "invoices";

    public string? RootPath => $"tenants/{crumb.GetExecutionContext().ContextKey}";
}

public class InvoiceCrumbs(IVolumeClient<TenantInvoices> invoices) { … }
```

- This is also how an application maps the context key to a folder.
- The context comes from the services of the crumb. When it is not registered, it is created with them, as crumb classes are.
- It is read once, when the client is created.
- An internal `InjectedVolumeClient<TContext>` in `Runtime.Orleans` is the class behind the registration, because the container cannot build an open generic service with a function. It passes all calls on.

**Both clients become scoped.** A client now belongs to one crumb: it has a volume and a folder. Each crumb has a scope of its own, so nothing changes for crumbs. But a singleton that takes a transient client would keep the one of the first crumb, and write the files of one tenant into the folder of another. A scoped one is refused there when the host validates scopes, which it does in Development.

### 6. Projects

- `Volume.AzureStorageBlobs` references `Runtime.Core`, and no longer `Azure.Data.Tables`, which it does not use.
- `Actions.Volume.AzureStorageBlobs.Orleans` references `Volume.AzureStorageBlobs`.
- Both stay not packable. 424-202 makes all packages packable together.

### 7. The Playground

`AddBlobVolumes()` in the silos, and the crumb `Filed` reads the file that started it.

### 8. Tests

| Project | What |
|---|---|
| `Volume.AzureStorageBlobs/test` (new, no Docker) | The registration in both orders, the volume and folder of a client, refused paths, volume keys and endpoints |
| `Volume.AzureStorageBlobs/testint` (new, Azurite) | Content and models: written, read, overwritten, missing, empty, broken, changed while it is read. A missing container. Listings with several pages, with and without a folder. Each listed path opens its blob |
| `Runtime.Orleans/test` | `VolumePaths`, `VolumeKeys`, the clients of `AddCrumble()`: no store, scoped, contexts with services |
| `Runtime.Orleans/testint` | A crumb gets an `IVolumeClient<TContext>` for its own context |
| `Actions.Volume.AzureStorageBlobs.Orleans/test` | The trigger starts a crumb with the key of its volume |
| `Actions.Volume.AzureStorageBlobs.Orleans/testint` | A crumb opens the blob that started it, in a volume that is not `default`, and so does the crumb that it calls under another context key |

Azurite does not change names as the real service does, so the rule for `\` and dots has unit tests only.

Both new projects run in `Crumble.AllTests`: the first in the required job `tests`, the second in the job `volumes`.

### 9. Documentation

`architecture.md`, `concept.md` and `planning.md` in `docs/Crumble`, `events.md` in `docs/42for.net/crumble`, `docs/github/workflows.md` and `CLAUDE.md`.

Two places tell the reader to let the crumb of a trigger only send a message, and to do the work in a crumb with a message trigger. That crumb has no volume from a trigger, so both get the volume context that it needs.

## Limits, which the documentation names

- Crumbs of all context keys see the same blobs, unless a volume context separates them.
- A plain `IVolumeClient` works in the volume that started the chain. So a crumb that is called from several chains, and has a file of its own, says where that file is with a volume context, also for `default`.
- A crumb that gets a path in a message has no volume from a trigger.
- With a context that has a `RootPath`, the path from a trigger does not fit, because it starts at the container.
- A name with a `/` at one of its ends needs `TrimBlobNameSlashes = false` in the options of the `BlobServiceClient`. Without it the client throws, where the SDK would open another blob.
- A chain that writes into the volume that started it starts itself again when the filter matches.
- Two crumbs that write the same path at the same time, from streams that cannot seek, can get an `InvalidBlockList` from the storage. The blob has the whole content of one of them. Models are not affected.
- A service that is a singleton must not take a volume client. Outside of Development nothing reports it.

## Out of scope

- Delete, move and `Exists` on `IVolumeClient`.
- Two stores in one application, and the map from a volume key to its store (424-482).
- Packages (424-202).

## Alternatives considered

| Alternative | Why not |
|---|---|
| A prefix for each context key, as in the coding plan of CodeRabbit (`contexts/k{base64url}/`) | A crumb could not open the blob that started it, and no other program would find the blobs by a name that people can read |
| A prefix for each key but `default` | The path of a trigger would work only until the first crumb with another key |
| `GetItems` returns full names, as today | With a `RootPath` they do not fit into `GetContent` |
| An exception for a missing blob | See above. A crumb that takes it for an error writes `?? throw …` |
| Only the comparison with `BlobClient.Name`, without a rule of our own | The real service changes some names after the SDK, and a listing has no `BlobClient` |
| The volume key as a part of the path, `scans:in/a.txt` | A second syntax for paths, and every crumb of a trigger would get another input than today |
| A property `VolumeKey` on the client | The crumb would have to know what its trigger already knows |
| `DownloadStreamingAsync` for `GetContent` | One call less for a small blob, but the content cannot seek, which readers of archives and images need |
