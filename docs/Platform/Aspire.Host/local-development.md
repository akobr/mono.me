# Local Development with the Aspire Host

`src/Platform/Aspire.Host` orchestrates the Platform locally:

```bash
dotnet run --project src/Platform/Aspire.Host/src
```

| Resource | What it is |
|---|---|
| `storage` | Azurite in a persistent container on the default ports (10000 blob, 10001 queue, 10002 table), so `UseDevelopmentStorage=true` works |
| `cosmos` | Cosmos DB emulator, see [Cosmos DB modes](#cosmos-db-modes) |
| `db-creator` | Runs `2sInitDb`: creates the database and its four containers, `core`, the shared `organizations`, and `events` and `leases` of the change events, seeds the organization `42dotnet` with its owner, and then the built-in [data set](../Storyteller/data-sets.md) `core`, the platform's own annotations of `42dotnet` / `main` / `default` (a second run finds it seeded already); explicit start, run it from the dashboard. It refuses a database that still has the containers of the earlier layout (`org.<organization>`, one per organization) and says how to seed again (see [Cosmos DB modes](#cosmos-db-modes)). `BaseAccount:Id` in the user secrets of the host names the owner's account id: the lower-case `{tid}:{oid}` under Entra ID, the `sub` under AuthKit or Keycloak. Without it, DbCreator seeds its legacy Entra ID `sub`, which matches no account. With the container emulator, and in the local mode with `StagingSeed:Enabled` set to `true` (the `*-local-cosmos` launch profiles set it), the host passes `stagingSeed__enabled=true`, so DbCreator seeds the fixed AuthKit staging accounts: the default staging user (`user_01M41P6G2TTSXXMM88WNVMRQKG`) as a second owner, and the organization `ui-tests` with the project `automation` for the UI automation tests, with both owners and eight AuthKit test users (`ui-test-{owner,admin,contributor,reader}-{1,2}@42for.software`) in their roles. Run on its own, DbCreator skips them unless `stagingSeed:enabled` is `true`. Access is merged into what is stored, so another run keeps the members and memberships added since the previous run. Its command **Create with options…** runs `db-creator-options`, a second DbCreator resource under it, once (started on its own, it only lists the data sets); it asks for the base account id (prefilled with `BaseAccount:Id`, else the default staging user `user_01M41P6G2TTSXXMM88WNVMRQKG`) and whether to seed the staging accounts (prefilled with the default above),; the plain Start of `db-creator` never reads them and keeps the defaults. |
| `db-seed` | Runs `2sInitDb seed showcase`: the built-in [data set](../Storyteller/data-sets.md#showcase) `showcase` of DbCreator, the `fabrikam` / `invoicing-suite` / `default` scope of the admin UI's showcase mock (about 240 annotations with their configurations, and 10 key/value pairs), with the owner of `BaseAccount:Id` as the Owner of the organization it creates; explicit start. It gets the API's vault (`AzureKeyVaults__default` of `keyvault`, `KeyValues__Protection__Emulator=true`) and waits for it, so the set's `Standard` pairs are encrypted with the key the API decrypts them with. Without `BaseAccount:Id`, when the host seeds the staging accounts (see `db-creator`), it runs with `--owner user_01M41P6G2TTSXXMM88WNVMRQKG`, the default staging user and second owner of `42dotnet`, so the same local sign-in opens `fabrikam`; in the local mode without `StagingSeed:Enabled` the owner is DbCreator's legacy Entra ID `sub`, which matches no account. The first seed fixes the owner: a later one, also with `--again`, uses the project as it is, so set `BaseAccount:Id` before the first start, or reset the emulator's volume to change it. It ensures the containers itself and needs nothing of `db-creator`; a second start reports the set as seeded already and writes nothing. Its command **Seed with options…** runs `2sInitDb seed` once as `db-seed-options`, a second DbCreator resource under it with the same Cosmos DB and vault (started on its own, it only lists the data sets), with what you pick in the dialog: the sets (a checkbox per folder of `DbCreator/src/data-sets`, `showcase` checked), a `--path` folder (such as the playground's `data/`; a relative folder is under the repository root, and DbCreator gets its full path), the owner (prefilled with the default above), `--organization`, `--project`, `--view`, and `--dry-run`, `--again`, `--force`, `--public-pairs-only`; it needs a set or a folder, and refuses to start while `db-seed-options` runs. The plain Start of `db-seed` never reads the options and keeps `seed showcase`. The exhibition of the admin UI's onboarding needs the set `exhibit` (seed it with the command) and the three `Exhibition` settings of the API, see [The exhibition](../development.md#the-exhibition) |
| `keyvault` | Lowkey Vault, the Key Vault emulator of key/value protection |
| `api-functions` | The Storyteller Azure Functions API; its [change events](#change-events) stay off unless the host's `ChangeEvents:Enabled` is `true` |
| `ui-admin` | The Vite dev server of the admin UI on port 5173; it waits for its two preparation steps below, see [Admin UI](#admin-ui) |
| `ui-admin-sdk` | Installs and builds the TypeScript SDK the admin UI depends on (`node scripts/prepare-local.mjs`), then finishes |
| `ui-admin-installer` | Installs the admin UI's packages (`npm run prepare:local`), then finishes |
| `mcp` | The [MCP server](../Storyteller/mcp.md) for AI assistants; explicit start, see [MCP server](#mcp-server) |

## Admin UI

The admin UI prepares itself, so a clean clone needs nothing but Node 22.18 or newer on `PATH`:

1. `ui-admin-sdk` runs `src/Platform/Storyteller/sdk.typescript/src/scripts/prepare-local.mjs`: `npm ci` when `package-lock.json` changed, `npm run build` when a build input changed (the entry files, `lib/`, `generated/`, the tsup and TypeScript configs, `package.json`, the lockfile).
2. `ui-admin-installer` (Aspire's own installer of the Vite app) runs `npm run prepare:local` in `src/Platform/ui.admin/src`: `npm ci` when the lockfile changed, or only a reinstall of the SDK's packed copy when just the SDK was rebuilt.
3. `ui-admin` starts Vite.

Each step keeps a SHA-256 of its inputs in a stamp file (`node_modules/.prepare-local-install`, `dist/.prepare-local-build`) and skips what is up to date. The first start of a clean clone takes a minute or two while npm downloads packages; later starts take seconds. A failed step keeps `ui-admin` waiting; the step's console log says why.

Restarting `ui-admin` alone does not run the two steps again: their earlier completed runs still satisfy its wait. To pick up changes made while the host runs (a new lockfile, SDK sources), start `ui-admin-sdk`, then `ui-admin-installer`, then restart `ui-admin`, or restart the host. The **Clean reinstall** command of `ui-admin` stops it, deletes the stamps, runs both steps in full and starts it again; use it when `node_modules` is broken. A full `npm ci` replaces `node_modules`, so stop `npm run dev:mock` of the same folder first.

Without Aspire, `npm run prepare:local` in the SDK folder and then in the admin UI folder does the same.

## Cosmos DB modes

The configuration value `Cosmos:Mode` picks the emulator:

| Mode | Emulator | Use it when |
|---|---|---|
| `container` (default) | The Linux vNext emulator in a persistent container with the named data volume `platform-cosmos-vnext-data` and its Data Explorer (a link on the `cosmos` resource); x64 and Arm, starts in seconds | Everyday work; nothing to install besides Docker |
| `local` | Windows Cosmos DB Emulator installed on the machine, reached through `ConnectionStrings:cosmos` | Request charges and indexing as in Azure (the vNext emulator charges a flat 1 RU, applies no range indexes, and answers an ordered listing, such as the key/values of a view, in one page when the API runs on Linux) |

The platform keeps every organization in one container, `organizations`, keyed by `/Organization` and then `/PartitionKey` (see [annotation-lifecycle.md](../Storyteller/annotation-lifecycle.md#containers)). The container mode moved from the classic Linux emulator (volume `platform-cosmos-data`) to the vNext emulator with that change (424-230), and its new volume starts empty: run `db-creator` once after the first start. The old volume is no longer used; remove it with `docker volume rm platform-cosmos-data` when you don't need its data. Data of the earlier layout is not migrated: DbCreator refuses a database with `org.*` containers, so delete the database `42.Platform.2S` (or use an empty volume) and run `db-creator` again.

The launch profiles `https-local-cosmos` and `http-local-cosmos` set the local mode and point at `https://localhost:8081/` with the well-known emulator key:

```bash
dotnet run --project src/Platform/Aspire.Host/src --launch-profile https-local-cosmos
```

In the local mode Aspire does not start or watch the emulator: install the [Windows emulator](https://learn.microsoft.com/azure/cosmos-db/emulator), start it before the host, and run `db-creator` once against it. For another endpoint, override `ConnectionStrings__cosmos` (environment or user secrets). An unknown mode fails the startup of the host. The services accept the self-signed certificate of either emulator on `localhost`.

On Windows `localhost` resolves to `::1` first, and the Windows emulator listens on `127.0.0.1` only, so a client that connects by the name waits about 2 s for the refused IPv6 attempt on every new connection. The API and `db-creator` connect `localhost` to `127.0.0.1` first (`EmulatorHttpHandler` of `Backend.Core`, also used for Lowkey Vault), so the connection string keeps `localhost`. The container mode is not affected: Aspire gives its emulator's IPv4 address.

A Windows emulator that limits the request rate (started with `/EnableRateLimiting`) gives each container of a database without shared throughput its own 400 RU/s. Parallel UI tests exceed it: the SDK retries the `429` answers for seconds, and the API answers `500` when the retries run out. Start the emulator with `/DisableRateLimiting`, or raise the throughput of the database `42.Platform.2S` in the emulator's Data Explorer.

## Change events

[Change events](../Storyteller/change-events.md) are off, as in the API's `local.settings.json`. Set `ChangeEvents:Enabled` to `true` in the configuration of the host to turn them on (its user secrets: `dotnet user-secrets set ChangeEvents:Enabled true --project src/Platform/Aspire.Host/src`, or `--ChangeEvents:Enabled=true` after `--` on the command line). The host then gives `api-functions`:

- `ChangeEvents:Enabled` = `true`, the feature;
- `AzureWebJobs.ProcessChangeRecords.Disabled` = `false`, the change-feed trigger switched on;
- `CosmosDbChanges`, the connection of the trigger, = the connection string of the `cosmos` resource (either mode); `local.settings.json` already sets Gateway mode (`AzureFunctionsJobHost__extensions__cosmosDB__connectionMode`), which the emulators need;
- `ChangeEvents:Webhooks:AllowPrivateNetworks` = `true`, so webhooks may post to `http://localhost:…` and other private addresses.

The variables have the names of `local.settings.json`, so they win over the file's values: the Functions host keeps a variable that is set already. The trigger needs the containers `events` and `leases`: run `db-creator` once (a database created before them gets them on that run; `db-seed` does not create them). Then watch a view with `GET http://localhost:7071/api/v1/{organization}/{project}/{view}/events` as a Reader of it. Without the switch the host passes none of these, and the API runs as before.

## MCP server

The host gives the `mcp` resource `Storyteller:BaseUrl`, the `http` endpoint of `api-functions` with `/api`. The MCP server signs its clients in with the deployment's identity provider and exchanges their tokens at the API, so both need settings:

- The user secrets of the MCP server: `Mcp:Provider` and `Mcp:Authentication:*` (the same provider as the API's `Auth:Provider`), and its actor, `Mcp:Actor:Id` with `Mcp:Actor:ClientSecret`, which only the Development environment accepts. `Mcp:ResourceUrl` is already `https://localhost:7180/mcp` in Development; set it only for another URL.
- The `local.settings.json` of the API: `Auth:TokenExchange:Enabled` set to `true`, and the actor in `Auth:TokenExchange:Actors`: its `Id`, the hex SHA-256 of the secret as `Authentication:ClientSecretHash`, and the MCP server's audiences as `SubjectAudiences`. The MCP server logs the audiences to list when it starts. With the exchange off, every tool answers that the API has the user token exchange turned off; without the actor, that the API does not accept the MCP server as an actor.

The setup per provider is in [MCP server](../Storyteller/mcp.md), and the whole recipe in its [Local development](../Storyteller/mcp.md#local-development).
