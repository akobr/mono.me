# Blob volume client

## Overview

This review covers [the plan](../2026-12-26%20Finish%20the%20blob%20volume%20client.md) for issue 424-197, step 1 of milestone 4 in [planning.md](../../planning.md). `AddBlobVolumes()` registers Azure Blob Storage as the store of all volumes, and an injected `IVolumeClient` uses it. A crumb can read, write and list content and JSON models. It opens a blob with the path that it gets from a volume trigger or from `GetItems`, also in the volume of a trigger that is not `default`. Integration tests cover this on Azurite.

The code follows the plan. What is different, and what the code review changed, is marked in the sections.

**What is different for a user:**

- `GetContent` gives `null` for an entity that does not exist, and not an empty stream.
- A crumb that takes a volume client in an application without a store is not created. Before, it got a client that did nothing.
- `IVolumeContext.SubPath` is gone, and `IVolumeClientFactory` has one method.

No package has been published, so this breaks nobody.

## What Was Done

### 1. The rules of a volume

As planned: on `IVolumeClient` and `IVolumeContext`, and for the stores in `VolumePaths`.

**From the code review:**

- **A `RootPath` with an empty part is refused.** The plan does not mention it, and the code cut slashes off both ends. So with `tenants/{key}` and the key `/`, the folder was the one of all tenants, although the key `..` was refused. An empty `RootPath` is refused too, and only `null` is the whole volume.
- **An entity with the JSON value `null` is a `JsonException`.** It looked like a missing one, which the plan rules out. A type that has a value for it, such as `JsonElement`, gets this value.
- **The plan says that reading fails when the entity changes before it is read to the end.** That is so before the first read, and after it only above the 4 MB that the SDK reads ahead. A smaller blob whose reading has begun is read to its end, in its old version. What holds for both is that the content is never a mix, and this is what the interface says now.
- A stream that can seek, is not empty and stands at its end is refused by the SDK. This stays, because it is mostly a stream that nobody set back, and the interface says it.

### 2. The factory

As planned. The factory without a store is `MissingVolumeClientFactory` in `Runtime.Orleans`, internal.

**From the code review:** the interface says that a client is not always disposed. The container disposes a plain client, but it does not know the one behind an `IVolumeClient<TContext>`.

### 3. `BlobVolumeClient`

As planned, with two additions for listings:

- **The blob of the client's own folder has no path.** Some tools create a blob `tenants/a/` for a folder. Below the `RootPath` `tenants/a` its path would be empty, and no method takes an empty path. So a listing skips it.
- **A name that does not start with the text is skipped.** An account with a hierarchical namespace takes `//` for `/`, so the listing of `tenants/a//` gives names that start with `tenants/a/`. Their paths would be cut at the wrong place.

### 4. `AddBlobVolumes()`

As planned: `EntryPoint.cs`, `BlobVolumeClientFactory` and `BlobStorage` in `Volume.AzureStorageBlobs`, and `VolumeSettings` in `Runtime.Core`.

### 5. Which volume, and `IVolumeClient<TContext>`

As planned: `VolumeKeys` in `Runtime.Core`, `InjectedVolumeClient<TContext>` in `Runtime.Orleans`, and the trigger sets `#Crumble.Exec.VolumeKey` for each start.

**From the code review:** a volume context that needs its own client is refused with an error that names it. A crumb class that is its own context looks as natural as `ILogger<T>`. But the container does not see what the context needs, so the two created each other until the thread waited for itself. Nothing was logged, the caller got a timeout after 30 seconds, and the silo did not stop.

### 6. Projects

As planned.

### 7. The Playground

As planned. Checked by hand under Aspire with three silos: `POST /dev/files/in/first%20file.txt`, and within a minute the crumb printed the path and the content of the file.

### 8. Tests

As planned.

| Suite | Before | Now |
|---|---|---|
| `Volume.AzureStorageBlobs/test` | none | 43 |
| `Volume.AzureStorageBlobs/testint` (Azurite) | none | 32 |
| `Runtime.Orleans/test` | 82 | 126 |
| `Runtime.Orleans/testint` | 69 | 70 |
| `Actions.Volume.AzureStorageBlobs.Orleans/test` | 126 | 127 |
| `Actions.Volume.AzureStorageBlobs.Orleans/testint` (Azurite) | 5 | 6 |

Each fix of the code review has a test that fails when the fix is taken out:

| Broken | A test that fails |
|---|---|
| A `RootPath` with an empty part is taken | `A_folder_with_an_empty_part_is_refused` |
| A context may need its own client | `A_context_that_needs_its_own_client_is_refused`, after its timeout |
| A listing keeps names that do not start with the text | `A_listing_has_only_paths_that_start_with_the_text` |
| The JSON value `null` is a missing entity | `Content_that_is_not_the_model_is_an_error` |
| A method does not pass its cancellation on | `A_cancelled_call_does_not_reach_the_storage` |
| The volume stays in the calls that the grain of the trigger makes | `A_crumb_starts_with_the_volume_of_its_path` |

### 9. Documentation

As planned.

## Code review

Four agents reviewed the change: the client, the runtime, the interfaces against the plan, and the tests. For each of them another one tried to refute the findings with a probe of its own. 13 of 17 findings held, two of them reported twice in full or in part. The ones that changed the code are in sections 1 and 5. The others:

- **A test that could not fail.** `StartContextTests` checked inside a write of the grain that no volume is left, and the grain catches what is thrown there. It now remembers the value and checks it after the sweep.
- **A grain that is not a crumb works in the wrong volume** when it takes a client, and nothing refuses it. The interface and `architecture.md` say so, and what to do instead.
- **Append and page blobs of other programs** cannot be replaced by content that goes up in blocks. The error is clear and the old blob stays, so it is a limit in `architecture.md`.
- The check for names that do not start with the text of the listing (section 3) had no test, because Azurite never gives such names. A unit test answers a listing itself now.
- The last part of the text for `GetItems` can end with a dot. This was only in the plan, and is now on the interface.

Four findings were refuted. Two of them were cheap to take in anyway: the test for the cancellation, and a clearer message for a path with a slash at its end.

**The fixes and the documentation were reviewed the same way**, by two agents and two that checked them. All six findings held, one of them reported by both, and are fixed:

- **Medium:** an empty `RootPath` was still the whole volume, although the fix and its documentation said that no part can be empty. A folder that is only a value, such as `RootPath => tenant`, was then the one of all tenants.
- **Medium:** `events.md` told the crumb that gets a path in a message to take a context, and the only context on the page has a `RootPath`. With it the crumb looks in another folder, gets `null`, and the file is lost without an error.
- Options for models replace the defaults. With a plain `JsonSerializerContext`, models that are already stored are read with empty properties. `architecture.md` says how to keep the names.
- Two writers at the same time get the error `InvalidBlockList` also from streams of 256 MB or more, not only from streams that cannot seek.
- This document was wrong about when a changed blob is still read to its end (section 1).

**CodeRabbit** had three comments on the pull request, all minor. Two were right about the text of the interface, and it is corrected: an empty stream is not refused, and `JsonElement` has a value of its own for the JSON value `null`. One is not done:

- **A listing gives the path `x/`, which the client then refuses to open** unless `TrimBlobNameSlashes` is `false`. The plan names this as a limit. The SDK cuts the slash off, so the client cannot open such a blob. Leaving the path out of the listing would hide an entity without a word, while the exception names the option to set.

## Not checked

- **Writing to a real storage account.** What Azure does with the names of blobs was run with reads of public containers, also in an account with a hierarchical namespace. Everything else ran on Azurite.
- Rights: which error a crumb gets without the right to read or to write.
