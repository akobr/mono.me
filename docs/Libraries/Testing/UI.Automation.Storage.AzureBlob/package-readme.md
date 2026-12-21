# 42.Testing.UI.Automation.Storage.AzureBlob

The **Azure Blob** recording store of the 42 UI automation framework. With `Recording:Store:Kind` `AzureBlob`, the recording sets of the test cases are kept in a blob container, laid out like the built-in `Folder` store: `<Recording:Store:Prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>.<suffix>`, and `…-<commit7>-<variant>.<suffix>` for the set of a variant of a test.

- Each file is put with `If-None-Match: *`. A blob that exists is a conflict, never an overwrite, so a set whose video is there is not written again. A put that fails leaves no blob.
- The store has no deletes. Retention is the container's business, such as a lifecycle rule.
- The store never creates the container. A missing container is an error that names it.
- No message shows the connection string or the query of the URL. The runtime masks both in its logs and reports.

| Key of `Recording:Store:AzureBlob` | What it is |
|---|---|
| `ContainerUrl` | The container's URL, e.g. `https://<account>.blob.core.windows.net/recordings`. It signs in with `DefaultAzureCredential` (`az login` locally, `azure/login` in CI): the Storage Blob Data Contributor role to write, Reader to read. With a SAS in its query (`sig=`), the SAS is its only credential |
| `ConnectionString` | A secret: set it only in the user secrets or `UITESTS_Recording__Store__AzureBlob__ConnectionString`. It wins over `ContainerUrl`, and `UseDevelopmentStorage=true` is Azurite |
| `Container` | The container's name, with `ConnectionString`. Without it, the container is the one `ContainerUrl` names |

Register it in the project's setup:

```csharp
public IReadOnlyList<IRecordingStoreProvider> RecordingStoreProviders { get; } = [AzureBlobRecordingStoreProvider.Instance];
```

```json
{ "Recording": { "Store": { "Kind": "AzureBlob", "Prefix": "cli", "AzureBlob": { "ContainerUrl": "https://<account>.blob.core.windows.net/recordings" } } } }
```

The provider takes the credential of a `ContainerUrl` without a SAS from its constructor, else from the services' `TokenCredential`, else it makes a `DefaultAzureCredential`. `AzureBlobRecordingStoreProvider.CreateContainerClient` gives a tool the same container client.

Documentation: [UI Automation](https://github.com/akobr/mono.me/blob/main/docs/Libraries/Testing/UI.Automation/readme.md), section "Recording".
