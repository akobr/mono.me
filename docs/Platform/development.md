# Running the Platform Locally

A cookbook for running the Storyteller API, the admin UI and the MCP server on one machine, signed in with the **AuthKit staging** environment. It collects the setup steps and the problems met along the way. The resources of the Aspire host are described in [Local Development with the Aspire Host](Aspire.Host/local-development.md), the MCP server in [MCP Server](Storyteller/mcp.md), the token exchange in [User Authentication](Storyteller/authentication.md#user-token-exchange), and the browser tests of the admin UI in [Admin UI Automation Tests](UI.Admin.AutomationTests/automation-tests.md).

## What runs where

| Piece | Where | Address |
| --- | --- | --- |
| Storyteller API (`api-functions`) | Aspire, Azure Functions host | `http://localhost:7071/api` |
| MCP server (`mcp`) | Aspire, explicit start | `https://localhost:7180/mcp` (Aspire's proxy; the process itself listens on a random port) |
| Admin UI (`ui-admin`) | Aspire, Vite; installs and builds its packages and the TypeScript SDK itself | `http://localhost:5173` |
| Cosmos DB, Azurite, Lowkey Vault | Aspire (containers) or the local Windows emulator | see the Aspire page |
| Sign-in | WorkOS AuthKit staging | `https://voluntary-entry-98-staging.authkit.app` |

The API runs in `Development` (Core Tools sets `AZURE_FUNCTIONS_ENVIRONMENT` under `func start`, also when Aspire starts it; the worker ignores `DOTNET_ENVIRONMENT`), so the MCP server can prove itself to the API with a client secret: no certificate and no tunnel are needed.

## 1. Tools

- .NET SDK 10 (`global.json`), Node 22.18 or newer, Docker Desktop.
- Azure Functions Core Tools 4, the current 64-bit build (`func --version`).
- Docker runs the Cosmos DB emulator of the Aspire host (the Linux vNext emulator) and of the tests (`STORYTELLER_TESTS_USE_CONTAINER=true`). The Windows Cosmos DB emulator is optional: run the host with the `https-local-cosmos` profile to use it, for request charges and indexing as in Azure. It needs an elevated (administrator) start; the Cosmos DB suites (`Backend.CosmosDb/test`, `Access.Certificates/testint`, `Access.Certificates.Azure.KeyVault/testint`, `DbCreator/testint`) use it at `https://localhost:8081` when `STORYTELLER_TESTS_USE_CONTAINER` is not set, and delete its database `42.Platform.2S`. Some of them (`KeyValueEndToEndTests` of `Backend.CosmosDb/test`, `Access.Certificates.Azure.KeyVault/testint`, and the tests of `Standard` key/value pairs of `DbCreator/testint`) also need Docker for Lowkey Vault.
- HTTPS dev certificate: `dotnet dev-certs https --trust`.

## 2. Trust the dev certificate in Node

The MCP Inspector and Claude Code run on Node, which ignores the Windows certificate store. Without this, Claude Code fails with *certificate signature failure* and the Inspector with *fetch failed*.

```powershell
New-Item -ItemType Directory -Force "$env:USERPROFILE\.aspnet\https" | Out-Null
dotnet dev-certs https -ep "$env:USERPROFILE\.aspnet\https\localhost.pem" --format PEM --no-password
Remove-Item "$env:USERPROFILE\.aspnet\https\localhost.key"
[Environment]::SetEnvironmentVariable("NODE_EXTRA_CA_CERTS", "$env:USERPROFILE\.aspnet\https\localhost.pem", "User")
```

Open a new terminal afterwards. Export again after `dotnet dev-certs https --clean`.

## 3. WorkOS AuthKit (staging)

Switch the dashboard to the **Staging** environment first; settings of Production have no effect on the staging AuthKit domain.

1. **Connect → Configuration**: turn on **Client ID Metadata Document (CIMD)** and **Dynamic Client Registration (DCR)**. MCP clients register themselves.
2. **Resource indicator**: add exactly `https://localhost:7180/mcp` (lower case, the port, no trailing slash) and, in its **…** menu, **Set as default**.
   Without it, AuthKit issues tokens whose `aud` is the environment's client id (`client_01M3MMV9SP2W3D7VDZ3242KJNR`), and the MCP server answers `401` with `error="invalid_token"` (in its log: `IDX10214: Audience validation failed`). Do **not** work around it by making that client id the MCP audience: it is also the audience of the admin UI and `sform` tokens, and listing it in the actor's `SubjectAudiences` makes the API refuse every ordinary user token.
3. **Scope**: dynamically registered clients get the OpenID scopes plus the environment's default scopes, which WorkOS support sets. For local testing use `openid` as the MCP scope; a real permission such as `mcp:access` needs WorkOS support to add it to the default scopes.
4. **Admin UI**: under **Redirects** of the application, the Redirect URI `http://localhost:5173/callback` and the Sign-out URI `http://localhost:5173/login` with **Set as default**; the CORS origin `http://localhost:5173`. Without the Sign-out URI, signing out of the admin UI ends on WorkOS' error page `app-homepage-url-not-found` instead of `/login`. The whole list, deployed hosts included, is the [WorkOS dashboard checklist](../../src/Platform/ui.admin/README.md#workos-dashboard-checklist) of the admin UI.

After changing WorkOS settings, clear the client's OAuth state and sign in again: a refresh token can keep the old audience.

## 4. API settings

The API, the MCP server and `sform` read **user secrets in the `Development` environment**, after their own settings files, so a user secret overrides a value of `local.settings.json`, `appsettings*.json` or `app.config.json`. Keep local and secret values there and the tracked files unchanged. The keys are the configuration keys (`:` between sections).

The API runs in `Development` under `func start` (see above), and `local.settings.json` already points at AuthKit staging (`Auth:Provider` `AuthKit`, `Auth:AuthKit:Issuer` the AuthKit domain). Add the actor of the token exchange for the MCP server as user secrets of the API:

```sh
cd src/Platform/Storyteller/Api.Functions/src
dotnet user-secrets set "Auth:TokenExchange:Enabled" "true"
dotnet user-secrets set "Auth:TokenExchange:Actors:0:Id" "mcp"
dotnet user-secrets set "Auth:TokenExchange:Actors:0:Authentication:ClientSecretHash" "<hex SHA-256 of the MCP secret>"
dotnet user-secrets set "Auth:TokenExchange:Actors:0:SubjectAudiences:0" "https://localhost:7180/mcp"
```

The same keys also work in the `Values` of `local.settings.json`; a user secret wins over them.

- An actor without `ClientSecretHash` (or another proof) and `SubjectAudiences` stops the API at start.
- Do not add `Auth:TokenExchange:AdditionalIssuers` for the AuthKit domain: `Auth:AuthKit:Issuer` already is that domain, and listing it again stops the API at start.
- A start warning is expected: *"The actor mcp of Auth:TokenExchange:Actors has no AllowedClientIds: a token any client got for its SubjectAudiences (https://localhost:7180/mcp) is accepted for the exchange. List the clients to narrow it, or set UntrustedClientRestrictions (for example ReadOnly and NoSecretReveal) for the clients outside TrustedClientIds."* Dynamically registered clients have unknown ids. To run as production does, where every client app reads only until it is trusted, also set `Auth:TokenExchange:Actors:0:UntrustedClientRestrictions:0` to `ReadOnly` and `Auth:TokenExchange:Actors:0:UntrustedClientRestrictions:1` to `NoSecretReveal`; the start log then has the notice *"The actor mcp of Auth:TokenExchange:Actors accepts a token of any client for https://localhost:7180/mcp; the clients outside its 0 TrustedClientIds get ReadOnly, NoSecretReveal."* instead (see [Client apps of the exchange](Storyteller/authentication.md#client-apps-of-the-exchange)).

Create the secret and its hash once:

```powershell
$secret = "<a random string>"
-join ([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($secret)) | % { $_.ToString("x2") })
```

The **hash** goes to the API, the **secret itself** to the MCP server. Giving the MCP server the hash makes every tool call answer *"The Storyteller API does not accept the MCP server as an actor of its token exchange…"*.

**Step-up**: a Debug build of the API leaves the [step-up](Storyteller/authentication.md#recent-sign-in-step-up) off, so secrets, roles and machines need no recent sign-in locally. To try it against AuthKit staging, set `Auth:StepUp:Enabled` to `true` (and `Auth:StepUp:MaxAge` to a short window such as `00:01:00`) as user secrets of the API.

**Sentry**: `local.settings.json` sets `Sentry:Dsn` to the project `2s-api`, so local runs and Aspire report their errors under the environment `development`; a user secret `Sentry:Dsn` set to an empty value turns it off; [error reporting](Storyteller/error-reporting.md) describes what an event carries.

**Logs**: the console shows what the API logs during a request, and of the libraries (the Azure SDK, `HttpClient`, ASP.NET Core) only warnings and errors. To see more, set for example `Logging:LogLevel:Azure` to `Information` as a user secret of the API ([telemetry](Storyteller/telemetry.md#locally)).

### The agreements

`local.settings.json` sets the [agreements](Storyteller/access.md#agreements) of the deployment: version `0.1` of the Customer License Agreement and of the Data Processing Agreement, with their URLs on 42for.software, the versions the onboarding of the admin UI shows, and the privacy policy (`Legal:PrivacyPolicyUrl`). So local runs and Aspire ask for them as production does: creating an organization or joining the exhibition needs the answer (business or private person) and the age (`400 SignUpIncomplete` otherwise) and the current versions (`409 AgreementVersionsOutdated` otherwise), and an account that has not accepted them is asked once by the admin UI.

To try a new version, set it as a user secret and restart the API; every account is asked again at its next sign-in:

```sh
cd src/Platform/Storyteller/Api.Functions/src
dotnet user-secrets set "Legal:CustomerLicenseVersion" "0.2"
dotnet user-secrets set "Legal:CustomerLicenseEffectiveFrom" "2027-01-01"
```

To run without agreements, as a self-hosted deployment does, set `Legal:CustomerLicenseVersion`, `Legal:CustomerLicenseUrl`, `Legal:DataProcessingVersion`, `Legal:DataProcessingUrl` and `Legal:PrivacyPolicyUrl` to empty values as user secrets, and remove the effective dates you set (`dotnet user-secrets remove "Legal:CustomerLicenseEffectiveFrom"`, and the same for `Legal:DataProcessingEffectiveFrom`). One to three of the four, a date or the privacy policy without them, or a value out of its format stop the API at its start.

## 5. MCP server settings

`src/Platform/Storyteller/Mcp/src/appsettings.Development.json` (tracked, so keep secrets out of it), or the same keys as user secrets of the MCP server:

```json
{
  "Mcp": {
    "Provider": "AuthKit",
    "ResourceUrl": "https://localhost:7180/mcp",
    "AdminUiUrl": "http://localhost:5173",
    "Authentication": {
      "Issuer": "https://voluntary-entry-98-staging.authkit.app",
      "Scope": "openid"
    },
    "Actor": {
      "Id": "mcp"
    }
  },
  "Storyteller": {
    "BaseUrl": "http://localhost:7071/api"
  }
}
```

The secret goes into user secrets:

```sh
cd src/Platform/Storyteller/Mcp/src
dotnet user-secrets set "Mcp:Actor:ClientSecret" "<the secret, not its hash>"
```

`Mcp:Provider` must be the API's `Auth:Provider`. To see why a token is refused, add `"Logging": { "LogLevel": { "Microsoft.AspNetCore.Authentication": "Information" } }` to the same file.

## 6. Start everything

```sh
dotnet run --project src/Platform/Aspire.Host/src --launch-profile https-local-cosmos   # or without the profile for the Cosmos container
```

1. Wait for `cosmos`, `storage`, `keyvault` and `api-functions`. Run `db-creator` once for a new database (with `BaseAccount:Id` = your WorkOS `user_…` id in the host's user secrets). For data to look at, start `db-seed` too: it seeds the `fabrikam` / `invoicing-suite` project of the admin UI's showcase, with you as its Owner (see [Seed data](#seed-data)). Its first start fixes that Owner, so set `BaseAccount:Id` before it.
2. Start `mcp` from the dashboard. Its console log shows `The API's Auth:TokenExchange:Actors entry 'mcp' must list these SubjectAudiences: https://localhost:7180/mcp.` and `Now listening on: https://localhost:<random port>`; always use port 7180, the proxy.
3. Make sure you have an account in the local database: sign in once through the admin UI or `sform` against `http://localhost:7071/api` (sform reads the AuthKit details from `v1/auth/configuration`).

   Run from source in `Development`, `sform` takes its local address from a user secret instead of an edit of `app.config.json`:

   ```powershell
   cd src/Platform/Cli/src
   dotnet user-secrets set "general:baseUrl" "http://localhost:7071/api"
   $env:DOTNET_ENVIRONMENT = "Development"
   dotnet run -- account register
   ```

   The installed `sform` tool never reads user secrets.

Checks:

```sh
curl http://localhost:7071/api/v1/auth/configuration                       # "TokenExchange": { "Enabled": true, "WriteConsents": false }, "StepUp": { "Enabled": false, … } in a Debug build
curl -k https://localhost:7180/.well-known/oauth-protected-resource/mcp     # the AuthKit domain as authorization server
```

Opening `https://localhost:7180/mcp` in a browser answers `405`: the server is stateless and only accepts `POST`. A `POST` without a token answers `401` with `WWW-Authenticate: Bearer resource_metadata=…`, which is correct.

The routing of the Functions host (it runs the first function, in the order of the function names, whose route matches; see [the annotation routes](Storyteller/annotation-lifecycle.md)) has a smoke test that changes nothing:

```powershell
$env:STORYTELLER_TEST_API_BASE_URL = "http://localhost:7071/api"
$env:STORYTELLER_TEST_TOKEN = "<access token of a Contributor>"
$env:STORYTELLER_TEST_ORGANIZATION = "<organization>"; $env:STORYTELLER_TEST_PROJECT = "<project>"   # STORYTELLER_TEST_VIEW: default
dotnet test --project src/Platform/Storyteller/Api.Functions/testint
```

## 7. Connect an MCP client

```sh
npx @modelcontextprotocol/inspector
```

Streamable HTTP, URL `https://localhost:7180/mcp`, **Connect**, sign in at AuthKit. Or Claude Code: `claude mcp add --transport http storyteller-local https://localhost:7180/mcp`, then `/mcp` to sign in.

What to try:

- `get_my_account`, `list_projects`: your account (`user_…`) and projects.
- `set_annotation`, then `get_annotation_history`: you, with `Via: "mcp"` and `ViaClient`, the id of the client app the API recorded (`client_01…` for a client that registered itself at AuthKit). The API's log has a line per request, with the actor and the client.
- A WorkOS user without a local account: *"No Storyteller account exists for this sign-in. Register once with sform or the admin UI."*
- `Mcp:SecretTools:Enabled=true`: the secret tools stay hidden under the default `NoSecretReveal`; `"Auth:TokenExchange:Actors:0:AllowSecrets": true` on the API (restart, sign in again) shows them, unless you also set the production-like `UntrustedClientRestrictions` above: `NoSecretReveal` there keeps them hidden for an untrusted client, so trust the client (`TrustedClientIds`) or drop that restriction first.
- `"Auth:TokenExchange:Actors:0:UntrustedClientRestrictions:0": "ReadOnly"` on the API (restart, sign in again): `tools/list` lists only the read tools, and a write answers *"The 2S API lets this client app only read for you, so the change was not made. …"* (`ActorReadOnly`). Adding the recorded `ViaClient` to `Auth:TokenExchange:Actors:0:TrustedClientIds:0` lifts it again. With `ReadOnlyWithoutConsent` in place of `ReadOnly`, you allow the client yourself: see [Write consents](#write-consents).
- The recorded `ViaClient` in `Auth:TokenExchange:DeniedClientIds:0` (restart): the next tool call is refused, and the one after it says *"The client app the person signed in with is blocked for this deployment. Use another app, sform or the admin UI."*
- The MCP sign-in token sent straight to the API (`curl -H "Authorization: Bearer <token>" http://localhost:7071/api/v1/access/account`) answers `401`.

### Write consents

A person can let one client app write in one project for a limited time ([Write consents](Storyteller/access.md#write-consents)). Locally the feature is off, because the actor has no `UntrustedClientRestrictions`. Turn it on with user secrets of the API:

```sh
cd src/Platform/Storyteller/Api.Functions/src
dotnet user-secrets set "Auth:TokenExchange:Actors:0:UntrustedClientRestrictions:0" "ReadOnlyWithoutConsent"
dotnet user-secrets set "Auth:TokenExchange:Actors:0:UntrustedClientRestrictions:1" "NoSecretReveal"
```

- Restart the API and sign in again in the client. The start log then says that the clients outside the `TrustedClientIds` get `ReadOnlyWithoutConsent, NoSecretReveal`, and `v1/auth/configuration` answers `"WriteConsents": true`.
- `ReadOnly` must not stay at another index: it wins, and the API warns at start that no write consent has an effect.
- The client's id must not be in `TrustedClientIds`: a trusted client writes without a consent.
- In `Development` the API starts although AuthKit staging has one issuer for everything. A deployed API refuses the setting then ([the checks at the start](Storyteller/authentication.md#restrictions-of-actors)).

A walk through it, with the admin UI, the API and the MCP server running:

1. Ask the client to change an annotation. `set_annotation` is refused with `WriteConsentRequired`.
2. The client calls `request_write_access` with the organization and the project. The answer has a `Code` such as `482-915-037` and `ApproveUrl`, `http://localhost:5173/account/ai-apps?code=482-915-037`. The host comes from `Mcp:AdminUiUrl` of `appsettings.Development.json`.
3. Open the link in the admin UI as the same person, compare the code, choose the time and press **Allow**. Another account gets `404 WriteConsentRequestNotFound` for the code.
4. Let the client repeat the change. `get_annotation_history` names you, with `Via` and `ViaClient`.
5. Let it try something that no consent allows, such as `@secret(db.password)` as a new value of a configuration. The answer is `WriteConsentNotEnough` with the reason.
6. Press **Revoke** on the card **AI apps** of `http://localhost:5173/account`. The next change is refused with `WriteConsentRequired` again.

A Debug build of the API skips the role checks and leaves the step-up off, so it doesn't ask for a recent sign-in in step 3. To try that too, set `Auth:StepUp:Enabled` as in [step 4](#4-api-settings).

To see only the pages, run `npm run dev:mock` in `src/Platform/ui.admin/src`: the mock API shows `http://localhost:5174/account/ai-apps` and the card on `http://localhost:5174/account` without a backend. The code `482-915-037` finds a request there.

## 8. Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `https://localhost:7180/mcp` in a browser: `405` | Expected; use an MCP client |
| *certificate signature failure* (Claude Code), *fetch failed* (Inspector) | Node does not trust the dev certificate; see [step 2](#2-trust-the-dev-certificate-in-node) |
| `401 invalid_token` from the MCP server; log `IDX10214 … Audiences: 'client_…'` | The resource indicator is missing in WorkOS staging; see [step 3](#3-workos-authkit-staging) |
| Signing out of the admin UI ends on `error.workos.com/user_management/app-homepage-url-not-found` ("Couldn't sign in") | `http://localhost:5173/login` is not a Sign-out URI of WorkOS staging, and staging has no default one; see [step 3](#3-workos-authkit-staging) |
| `403 insufficient_scope` | The token lacks `Mcp:Authentication:Scope`; use `openid` locally |
| *The Storyteller API does not accept the MCP server as an actor…* | The MCP secret does not hash to the API's `ClientSecretHash` (often the hash was given to the MCP server), the actor id differs, or the API does not run in `Development` |
| *The subject token is not accepted for this actor.* | `SubjectAudiences` does not hold the token's `aud`; the API's log names the reason |
| *The API has the user token exchange turned off* | `Auth:TokenExchange:Enabled` is not `true`, or the API was not restarted |
| The API stops at start: *Unhandled exception. System.InvalidOperationException: DEV_AUTH: this Debug build of the Storyteller API …* | A Debug build (`DEV_AUTH`, which skips the checks of users) starts only in `Development` and outside the hosting platforms. Unset an `ASPNETCORE_ENVIRONMENT` or `AZURE_FUNCTIONS_ENVIRONMENT` of another value in the shell, or run a Release build (`-c Release`); never deploy a Debug build. A local Kubernetes cluster sets `KUBERNETES_SERVICE_HOST` in its pods, so a Debug build is refused there too |
| `aspire run` ignores the profile | Use `dotnet run --project src/Platform/Aspire.Host/src --launch-profile <name>` |
| Requests of the local API take about 2 s after a pause, with the Windows Cosmos DB emulator | A client that connects to `localhost` tries `::1` first, and the emulator listens on `127.0.0.1` only. The API connects to the emulators over IPv4 first since 424-166; update the branch. The Functions host listens on IPv4 only too: a .NET client of `http://localhost:7071` (the MCP server, `sform`) waits for the IPv6 attempt on each new connection, `http://127.0.0.1:7071` does not |
| `500` with `TooManyRequests (429)` in the API's log, slow requests while UI tests run in parallel | The emulator limits the request rate; see [Cosmos DB modes](Aspire.Host/local-development.md#cosmos-db-modes) |
| Cosmos DB tests with `STORYTELLER_TESTS_USE_CONTAINER=true` fail with `500` `PostgresError(SqlState(E58P01))` or "cannot drop portal" | A vNext emulator whose start-up package update replaced its running PostgreSQL, or the moved image tag (424-310). The suites now pin the image by digest and block the update, so they start a new container; remove the old reused ones, which a restart does not repair: `docker rm -f $(docker ps -aq --filter label=net.42for.tests.cosmos)` |

Decoding a token's claims without a tool:

```powershell
$t = "<access token>"; $p = $t.Split('.')[1].Replace('-','+').Replace('_','/'); $p += '=' * ((4 - $p.Length % 4) % 4)
[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($p))
```

Expect `iss` = the AuthKit domain, `aud` = `https://localhost:7180/mcp`, `sub` = `user_…` and `scope` with the MCP scope.

## Seed data

DbCreator (`2sInitDb`) seeds [data sets](Storyteller/data-sets.md), folders in the format of a view export, into an organization, project and view that it creates when they are missing, with your account as their Owner. A seed keeps what exists, creates what is missing, and skips a set it has seeded already.

| Set | Into | Seeded by |
| --- | --- | --- |
| `core` | `42dotnet` / `main` / `default` | Every run of `db-creator` (`2sInitDb`) |
| `showcase` (with 10 key/value pairs) | `fabrikam` / `invoicing-suite` / `default` | `db-seed` (`2sInitDb seed showcase`) |
| `exhibit` (the demo of Acme Corp and Globex) | `fourth-wall` / `toons-and-tyrants` / `default` | `2sInitDb seed exhibit`, with the vault below |
| `large` (16,017 annotations) | `acme` / `billing` / `default` | `2sInitDb seed large` |
| `playground` | `42dotnet` / `main` / `default` | `2sInitDb seed --path src/Platform/Storyteller/Playground/data` |
| `exhibit` | `fourth-wall` / `toons-and-tyrants` / `default` | `2sInitDb seed exhibit`, see [The exhibition](#the-exhibition) |

In the Aspire host, the command **Seed with options…** of `db-seed` seeds any of these without the command line: pick the sets (or give the playground's folder), the owner and the flags in its dialog, and it runs with the host's Cosmos DB and vault. **Create with options…** of `db-creator` does the same for the base account id and the staging accounts.

From the command line, DbCreator reaches the Windows emulator of its `app.config.json`. For the container of the Aspire host, set `ConnectionStrings__cosmos` to the value the dashboard shows in the environment of `db-creator`, and `baseAccount__id` to your account id:

```powershell
$env:ConnectionStrings__cosmos = "<from the dashboard>"
$env:baseAccount__id = "user_01…"
dotnet run --project src/Platform/Storyteller/DbCreator/src -- sets
dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed large --dry-run
dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed large
```

A set with `Standard` key/value pairs (`showcase`, `exhibit`) needs the vault of the API too, or the seed refuses it before it writes anything: set `AzureKeyVaults__default` to the endpoint of `keyvault` that the dashboard shows in the environment of `db-seed`, as it is (`https://localhost:<port>/`, the host the API uses, or the API cannot decrypt the pairs), and `KeyValues__Protection__Emulator` to `true` (see [key-values.json](Storyteller/data-sets.md#key-valuesjson)).

DbCreator has two test projects: `DbCreator/test`, the unit tests (no database), and `DbCreator/testint`, which seeds against a Cosmos DB emulator and deletes its database `42.Platform.2S`, so give it a container (see [1. Tools](#1-tools)):

```sh
dotnet test --project src/Platform/Storyteller/DbCreator/test
STORYTELLER_TESTS_USE_CONTAINER=true dotnet test --project src/Platform/Storyteller/DbCreator/testint
```

### The exhibition

The onboarding of the admin UI offers a new user the exhibition, a demo project they join as a Reader ([access](Storyteller/access.md#exhibition)), and its Organizations page offers it to a user who has an account and is no member of it. The API has one only with three settings, and `local.settings.json` stays without them, because the owner is your own account. Without them the onboarding has no exhibition step, and Organizations no card of it. To turn it on:

1. Seed the set `exhibit` with your account as the owner. Pass it as `--owner`, with the Windows emulator and with the container of the Aspire host alike: without it and without `baseAccount__id`, DbCreator falls back to its legacy owner, which matches no account. It goes into its own names, `fourth-wall` / `toons-and-tyrants`, or into others with `--organization` and `--project`:

   ```powershell
   dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed exhibit --owner user_01…
   ```

   The seed does not bring the key/value pairs of the set yet (424-265). Import them with `sform` as the set's [README](../../src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/README.md) says, or a resolved read of many of its configurations answers `422`.
2. Give the API the organization, the project and the owner of the seed, as user secrets or as the environment variables `Exhibition__Organization`, `Exhibition__Project` and `Exhibition__Owner`, and restart it:

   ```sh
   cd src/Platform/Storyteller/Api.Functions/src
   dotnet user-secrets set "Exhibition:Organization" "fourth-wall"
   dotnet user-secrets set "Exhibition:Project" "toons-and-tyrants"
   dotnet user-secrets set "Exhibition:Owner" "user_01…"
   ```

   Or set them in the platform, in the API's [own configuration](Storyteller/own-configuration.md), which the Aspire host turns on (a Release run of it only with the user secret `Parameters:storyteller-api-key`): they apply within a poll (10 s), without a restart, and the user secrets of the same names still win:

   ```sh
   sform account set -p 42dotnet.main -v default
   sform story config set exe.42.storyteller.system -x "Exhibition.Organization=fourth-wall" -x "Exhibition.Project=toons-and-tyrants" -x "Exhibition.Owner=user_01…"
   ```

   The paths of `-x` need an `sform` built from this repository: the one on NuGet stores such a path as a single top-level property, without an error, and the API then takes nothing from it ([Write a configuration](../42for.net/cli/sform.md#write-a-configuration)).

Set all three or none: one or two of them, a name that is not a valid name, or an owner with white space around it stop the API at its start (in the platform: the document is rolled back, and the previous exhibition stays). The API offers the exhibition only while the account of `Exhibition:Owner` is the Owner of the project and no other account is its Administrator or Owner; otherwise it answers `404` and logs a warning that says why. So give a second test user a role below Administrator in that project. The onboarding shows to a user without an account, so sign in as another user than the owner.

The [exhibition playground](Exhibition/exhibition.md), a SPA with four demo applications and the scenarios that change them, runs on top of this exhibition and on a view of its own, `stage`. It has its own Aspire host: [Running the Exhibition Playground Locally](Exhibition/local-development.md) has the setup and the commands.

## UI automation tests

The admin UI's browser tests (`src/Platform/UI.Admin.AutomationTests`) run against this local stack with the `dev` profile (`UITESTS_PROFILE=dev`: `Target:BaseUrl` `http://localhost:5173`), like against a deployed one: `Target:SignIn` `AuthKit` with pool users of AuthKit staging that have accounts and the configured organization, project and view in the local database. Without the stack, the admin UI's mock build (`npm run dev:mock`, the `mock` profile) needs no backend. Everything else, including the CI workflow, is in [Admin UI Automation Tests](UI.Admin.AutomationTests/automation-tests.md).

The CLI's tests (`src/Platform/Cli.AutomationTests`) run the source build of `sform` against the local API with the same profile (`Target:BaseUrl` `http://localhost:7071/api`), signed in with their own pool through the device code ([CLI Automation Tests](Cli.AutomationTests/automation-tests.md)). The journeys (`src/Platform/Journeys.AutomationTests`) cross the admin UI, `sform` and the API in one test, so they need both the admin UI on port 5173 and the API on port 7071 ([Journey Automation Tests](Journeys.AutomationTests/automation-tests.md)). They lease the admin UI tests' users: run them after the admin UI tests, never at the same time.

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"   # the admin UI on :5173
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"        # sform against the API on :7071
UITESTS_PROFILE=dev dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/**[Category=Journey]"      # the journeys: the admin UI and the API
```

The Aspire host has the admin UI tests (`ui-tests-elementary`, `ui-tests-all`) and the journeys (`ui-tests-journeys`) as resources under `ui-automation`, started by hand, with the pool passwords of the admin UI tests' user secrets, which the journeys share.

## Against a deployed API

The staging API does not run in `Development`, so a client secret is refused there. The MCP server then proves itself with a client assertion key (`Mcp:Actor:ClientAssertionKey`), and the API must download its public key from `https://<server>/.well-known/jwks.json` over public HTTPS on port 443. Locally that needs a tunnel, for example Microsoft Dev Tunnels:

```sh
winget install Microsoft.devtunnel
devtunnel user login
devtunnel create storyteller-mcp --allow-anonymous
devtunnel port create storyteller-mcp -p 7180 --protocol https
devtunnel host storyteller-mcp
```

Use the tunnel URL for `Mcp:ResourceUrl`, the WorkOS resource indicator, the actor's `SubjectAudiences` and its `ClientAssertion:JwksUri`, and set `MachineAuth:Federation:PublicBaseUrl` on the API to exactly the MCP server's `Storyteller:BaseUrl`. See [Credentials of the actor](Storyteller/mcp.md#credentials-of-the-actor).
