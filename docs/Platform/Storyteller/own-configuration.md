# The Platform's Own Configuration

The 2S Platform reads its own configuration from the platform, one part at a time, through the same packages a customer uses. It is the everyday proof that the core concepts work for a real application: a key in the hierarchy, inheritance, the [.NET configuration provider](configuration-provider.md), machine access, conditional reads and the live refresh.

| Part | Reads its configuration from the platform | How |
| --- | --- | --- |
| Storyteller API (`Api.Functions`) | Locally through the Aspire host, and in a deployment as its Federated machine on its managed identity (phase 2) | The provider, with a deferred startup and the sections of the API |
| MCP server | Not yet (phase 3) | – |
| DbCreator | Not yet (phase 4) | – |
| Scheduler and Supervisor | Not yet (phase 5) | – |
| `sform` and the admin UI | Through the API: they run on the machines of end customers, where a machine credential is not safe | They ask [an internal endpoint of the API](#the-clients), which answers their public settings |

The plan and its phases: [The Platform Uses Its Own Configuration](specs/2026-12-01%20The%20Platform%20Uses%20Its%20Own%20Configuration.md), for the clients [Configuration of the Clients from the Platform](specs/2026-12-21%20Configuration%20of%20the%20Clients%20from%20the%20Platform.md), and for production [The API Reads Its Own Configuration in Production](specs/2026-12-21%20The%20API%20Reads%20Its%20Own%20Configuration%20in%20Production.md).

## The API

The API reads its own configuration from itself: the provider calls the API's resolved read of a configuration of the project `42dotnet.main`, as a customer's application calls it.

### The configuration

`STORYTELLER_KEY` names it. The Aspire host uses the execution `@42dotnet.main.default.exe.42.storyteller.system`, which the built-in data set [`core`](data-sets.md) seeds into every database:

| Annotation | What it holds for the API |
| --- | --- |
| `rst.storyteller` | What every deployment of the API shares |
| `exe.42.storyteller.system` | What is this deployment's own, such as its exhibition and [what it turns off](#what-the-platform-turns-off) |

The effective document of the execution merges its ancestors (`sbt.42`, `rst.storyteller`, `usg.42.storyteller`, `cnt.42.system`) and the type templates of the view. `cnt.42.system` holds `IsSystem`, `Number` and `Text`, which the API does not take (see [Sections](#sections)). `rst.storyteller` can also hold `Plans`, the definitions of the [plans](plans.md#the-definitions) of the organizations. They are no settings: the API leaves them out here too and reads them from the database when it needs them.

### Sections

The API takes only these top-level sections of the document; the provider leaves every other member out and logs its name at Information:

| Section | Settings | Consumed by |
| --- | --- | --- |
| `Exhibition` | `Organization`, `Project`, `Owner` ([the exhibition](access.md#exhibition)); outside Development only with [its pins](#the-pins-of-the-exhibition) | `ExhibitionHttp`, through `IOptionsMonitor`, once per invocation, and `ExhibitionDeletionProtection`, on each question whether a target may be deleted or purged |
| `Clients` | `Sform` and `AdminUi`, each with `SentryDsn`, `PostHogProjectToken` and `PostHogHost`, and for `AdminUi` also `ShowNotOffered` ([the clients](#the-clients)) | `InternalClientsHttp`, through `IOptionsMonitor`, once per request |
| `Availability` | `MachineKinds` and `SecretLevels`: [what the platform turns off](#what-the-platform-turns-off) | `PlatformAvailability`, which reads the section again at every change |

`OwnConfigurationEntryPoint.Sections` (`Api.Functions/src/OwnConfiguration/`) is the list. A section is added only when:

1. its consumers follow a change: `IOptionsMonitor<T>` (or a read of `IConfiguration` when it is needed), with `ValidateOnStart`, so a document that fails the validation is rolled back instead of applied. `Availability` is the exception: it is read without a validation, so a mistake in it never rolls back the other sections, and a roll back of the others leaves it alone;
2. every key in it is safe for any writer of the configuration's chain to set (see [Trust](#trust)). `Exhibition` is so only with its organization and owner pinned in the app settings, so outside Development the API takes it only then.

`OwnConfigurationEntryPoint.SectionsFor` chooses the sections at the start, and the API logs them: "The API reads its own configuration … the sections …, as …".

#### The pins of the exhibition

Outside `Development` the API takes the section `Exhibition` only while both `Exhibition__Organization` and `Exhibition__Owner` are set as app settings (environment variables; `Exhibition:Organization` works too). They sit above the platform, so the platform can choose only the project: one of the operator's organization that the operator's account owns, which `ExhibitionHttp` checks at every offer and join. Without both pins the section is left out, the start logs why at Information, and the platform cannot reach the exhibition at all; the settings of the clients and what it turns off still come from it. In `Development` no pin is needed.

With the pins and no `Exhibition__Project`, the exhibition is pinned and waits for its project: valid, and not offered (`404`) until the platform names a project. Until then no project of the pinned organization can be deleted, nor the organization itself; afterwards the organization and the named project cannot ([Deleting it](access.md#deleting-it)). The pins are valid only while the own configuration is on: with `OwnConfiguration__Enabled` off nothing could name the project, so the start stops and names `Exhibition:Project` and `OwnConfiguration__Enabled`. Every start of such a deployment begins so, because the first read comes after the start. `Exhibition__Project` as an app setting wins over the platform's project, as every app setting wins.

These never become sections: `Auth`, `MachineAuth`, `Kestrel`, `AllowedHosts`, `Sentry`, `AzureKeyVaults`, `KeyValues`, `Plans`, `ConditionalReads`, `Deletion` (the restore window of every tenant) and the retentions of the audit trails. Settings that are read while the services are registered (the provider of users, the vaults, Sentry) cannot follow the platform anyway.

#### What the platform turns off

The section `Availability` turns machine kinds and secret levels off for every project of the deployment, while the API runs and without a restart:

```json
{
  "Availability": {
    "MachineKinds": { "ClientCredentials": false },
    "SecretLevels": { "Hyok": false }
  }
}
```

```sh
sform account set -p 42dotnet.main -v default
sform story config set exe.42.storyteller.system -x "Availability.SecretLevels.Hyok=false"   # off
sform story config set exe.42.storyteller.system -x "Availability.SecretLevels.Hyok=true"    # as the app settings say
```

Each instance follows with its next poll: 10 s with Aspire, 150 s in production. The paths of `-x` need an `sform` built from this repository, as [below](#locally-with-aspire). What then answers `409 FeatureNotOffered`, and what still works, is in [Kinds a deployment turns off](authentication.md#machine-authentication-policy) and [Levels a deployment turns off](key-values.md#levels-a-deployment-turns-off). The steps and the checks of production are in the runbook: [Turning a machine kind or a secret level off](../Deployment/runbook-azure-production.md#turning-a-machine-kind-or-a-secret-level-off).

- **Only `false` means something.** A name that is missing or `true` follows the app settings (`MachineAuth:DisabledCredentialKinds` and `KeyValues:DisabledProtections`). So the platform can only offer less than the app settings, never more.
- **The names** are those of the machine credential kinds and of the protection levels, in any case.
- **A mistake is a warning, never a failure.** An unknown name is ignored, also one in place of `MachineKinds` or `SecretLevels`. A value that is neither `true` nor `false` counts as `false`. The rest of the document, such as the settings of the clients, applies as before, and each problem is in the log once. After a change of what is off, the log says "The deployment has these features turned off now: …" at Information.
- **A mistake in another section doesn't undo it.** A document whose `Clients` or `Exhibition` fails its validation is rolled back for them, but what its `Availability` turns off stays off.

**What it can never turn off.** These are ignored, with a warning:

- `Federated`, the kind of `MachineAuth:DefaultCredentialKind` (`ApiKey`), and the kind of the machine that the API reads this configuration with. Otherwise the API could no longer read that something is on again;
- `Public` and `Standard`, which belong to every deployment.

**The first 10 seconds.** An instance starts to answer before it has read its own configuration. A request that needs something the platform could still turn off waits for that read, until 10 seconds after the start. That is a machine with a certificate or client credentials, a value of the level `Hsm`, `Byok` or `Hyok`, or the question [what an organization can use](plans.md#reading-the-features). Everything else never waits: people, API keys, federated machines, public pairs and `Standard` secrets. When the read doesn't succeed in that time, the app settings alone decide until one does, and the log has an error. So a feature that must be off from the first request on belongs in the app settings. Without the own configuration nothing waits.

**Its own secrets.** The configuration of the API must not bind a secret of the level `Hsm`, `Byok` or `Hyok`: the API couldn't read it any more once the level is off.

### Turning it on

| Variable | Value |
| --- | --- |
| `OwnConfiguration__Enabled` | `true`; unset or `false` turns it off, any other value stops the start. Outside `Development` the exhibition needs [its pins](#the-pins-of-the-exhibition) |
| `STORYTELLER_ENDPOINT` | The API's own base URL, `/api` included |
| `STORYTELLER_KEY` | The full key of the configuration |
| `STORYTELLER_CLIENT_ID` with `STORYTELLER_MANAGED_IDENTITY_RESOURCE` (a deployment), `STORYTELLER_API_KEY` (locally), or another [credential](configuration-provider.md#credentials) | A machine of `42dotnet.main`; required by a Release build. Outside `Development` any credential but a Federated one (a key, a client secret, a certificate, a token file) is logged as a warning: a deployment reads as its Federated machine |
| `STORYTELLER_REFRESH_INTERVAL` | Optional: 2 minutes by default; the Aspire host sets 10 s, and production polls every 150 s |

- **An explicit switch.** `sform` reads the same `STORYTELLER_*` variables, so a developer's shell never turns the API's own configuration on.
- **Wrong settings stop the start**, as other wrong app settings do: the switch on without a key or an endpoint, or, in a Release build, without a credential (it would read anonymously and get `401` at every poll).
- **Not taken:** `STORYTELLER_CACHE_DIR` (the API keeps no disk cache, which would be applied at every start) and `STORYTELLER_OPTIONAL` (it means nothing to a deferred source). The mode is always `resolved`.

### The order of the sources

The platform < the environment variables (the app settings, and locally `local.settings.json`) < the command line < the user secrets of Development. An app setting always wins over the platform, so it stays the way to override a value, and setting a section in one place only avoids a mix of the two.

### The startup

The source starts [deferred](configuration-provider.md#deferred-startup): the API never waits for its own answer, and no answer of the platform can stop it.

1. `Build()` reads nothing. Until the first read, the API serves the values of its other sources.
2. When the host has started (the worker is connected to the Functions host, and `ValidateOnStart` has run), `AddStorytellerConfiguration()` starts the first read. A lone instance answers its own read: the Functions host holds the request until the worker serves it. The provider tries each attempt for 5 s, three times again within `ReadTimeout`, and the polls [about 15, 30 and 60 seconds](configuration-provider.md#after-a-failed-read) after its failure cover a slower start.
3. Then it polls every `RefreshInterval`. A changed document reaches `IOptionsMonitor` at once; a failed read keeps what is applied and logs a warning, and a temporary failure is tried again [sooner](configuration-provider.md#after-a-failed-read).

### Credentials

- **A Debug build** (`DEV_AUTH`, a run of the Aspire host in Debug) serves the read without a credential, as the actor `System`, which has secret rights: a local self-read gets the secret values of the whole chain from the server, into memory only. It does not prove the machine access.
- **A Release build** needs a machine of `42dotnet.main` with exactly `Configuration.Read`, restricted to the key, without `Secrets.Read` and without a certificate. Locally an API key:

  ```sh
  sform account set -p 42dotnet.main -v default
  sform account machine create -a exe.42.storyteller.system --scope configuration-read
  ```

- **A deployment** reads as a Federated machine on the managed identity of the Function App, without any secret: the SDK asks the identity endpoint for a token of `prod-2s-api-mi` for the audience `api://<application id of "2S Platform Machine Federation">` and exchanges it at the token endpoint of `42dotnet.main` ([Azure managed identity](authentication.md#azure-managed-identity)). See [In a deployment](#in-a-deployment).

  Without `Secrets.Read` a secret binding comes back as its `@…` text, which the provider applies as written with a warning, and the read never fails on withheld secrets. The document of the API needs no secrets.

### Trust

Writing the effective configuration of the API's key chooses the API's sections, today its exhibition, the telemetry settings of the clients, and what the platform turns off. The writers are:

- the Contributors and above of `42dotnet.main`, through the configurations of `rst.storyteller`, `sbt.42`, `usg.42.storyteller`, `cnt.42.system` and `exe.42.storyteller.system`;
- the writers of the view's templates of those types, and an Administrator's view import;
- machines with `Configuration.Write`, `Template.Write` or `Configuration.Transfer` in the project.

The checks of the exhibition (its owner is the project's only Owner or Administrator) do not stop a writer who names their own project and account, nor one who names any other project whose only Owner they know (an account id shows in member lists and audit stamps), in any organization: every signed-in user is then offered that project with its description, and may join it as a `Reader`. The joined users stay `Readers` after the document is changed back. So keep the members of `42dotnet.main` to the operators of the deployment, and give the project no writing machine. The platform's history and audit of the configuration name every writer, and the access audit records every join ("Joined the exhibition."). That is why a deployment takes the exhibition only with [its pins](#the-pins-of-the-exhibition): the platform then chooses only a project of the operator's organization that the operator owns, and the rest of this paragraph applies to a local run only.

**Never delete the project the API reads itself from**, nor its organization (`42dotnet.main` and `42dotnet` of the platform's own deployments): nothing refuses it, only the exhibition is protected. A [deleted](access.md#deletion) project refuses the API's machine with `401`, so a running instance keeps its last values, and every instance that starts later has none: the clients' configuration stays `503 ClientsConfigurationUnavailable`, and an exhibition whose project the platform names is not offered. Restore the project within its window; after the purge the machine and the configuration have to be made again.

With `Clients` a writer can turn the telemetry of `sform` and the admin UI off, or send it to a Sentry project and a PostHog project of their own: the error reports and the usage data that [sform](../../42for.net/cli/sform.md#telemetry) and the [admin UI](../../../src/Platform/ui.admin/README.md#telemetry) describe, never a token or a secret. A deployed admin UI sends only to the origins its deployment allows in the content security policy. A writer can also choose whether the admin UI shows [what the deployment doesn't offer](#what-the-admin-ui-shows): that changes what people see, never what the API allows. No setting of the section reaches the sign-in or the address of the API.

With `Availability` a writer can stop the machines and close the secrets of the kinds and levels that can be turned off, for every organization, until somebody corrects the document. Nothing is lost, and nobody gets more than the app settings allow.

### Locally, with Aspire

The [Aspire host](../Aspire.Host/local-development.md) wires the API to itself with the [Storyteller integration](aspire.md):

- the resource `storyteller`, pointed at `http://127.0.0.1:<port of api-functions>/api` with the view `42dotnet` / `main` / `default`;
- `api-functions` with `WithReference(storyteller)`, `WithExecution("42", "storyteller", "system")` and `OwnConfiguration__Enabled=true`;
- a machine only when the AppHost's user secret `Parameters:storyteller-api-key` is set; otherwise the Debug API reads as `System`;
- in a Release run of the host, which starts a Release API that needs the machine, only with that user secret: without it the own configuration stays off.

Start `db-creator` once: until it has seeded `core`, the API's reads of itself fail, which it logs at every poll (`500` while the database does not exist, because every request first asks whether its target is [deleted](access.md#deletion); then `404` until the set is there). Then set the exhibition in the platform and watch the API take it within a poll:

```sh
sform account set -p 42dotnet.main -v default
sform story config set exe.42.storyteller.system -x "Exhibition.Organization=fourth-wall" -x "Exhibition.Project=toons-and-tyrants" -x "Exhibition.Owner=<account id>"
```

The paths of `-x` need an `sform` built from this repository: the one on NuGet stores such a path as a single top-level property, without an error, and the API then takes nothing from it ([Write a configuration](../../42for.net/cli/sform.md#write-a-configuration)).

The project must exist and be owned by that account, as for the app settings: see [The exhibition](../development.md#the-exhibition). `GET v1/access/exhibition` offers the project from the next request. The line "Applied version … of the configuration @42dotnet.main.default.exe.42.storyteller.system" is only in the output window of an attached debugger ([telemetry](telemetry.md#locally)).

### In a deployment

`main.bicep` writes the settings with `ownConfigurationEnabled = true` (off by default):

| App setting | Value |
| --- | --- |
| `OwnConfiguration__Enabled` | `true` |
| `STORYTELLER_ENDPOINT` | `https://<apiHostName>/api`: the API reads from itself through its custom domain |
| `STORYTELLER_KEY` | `ownConfigurationKey`, by default `@42dotnet.main.default.exe.42.storyteller.system` |
| `STORYTELLER_CLIENT_ID` | `ownConfigurationMachineId`: the API's Federated machine |
| `STORYTELLER_MANAGED_IDENTITY_RESOURCE` | `api://<ownConfigurationAppId>`, the application id of "2S Platform Machine Federation" |
| `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` | The client id of `prod-2s-api-mi`, the user-assigned identity |
| `STORYTELLER_REFRESH_INTERVAL` | `ownConfigurationRefreshInterval`, `150s` in production |

None is a secret. The exhibition's parameters may then leave the project out: `exhibitionOrganization` and `exhibitionOwner` stay as the pins, and the platform names the project. The steps of the operator (the identity's assignment, the trusted issuer, the machine, the deployment, the checks, and the admin UI's telemetry handed over) are in the runbook: [The API's own configuration](../Deployment/runbook-azure-production.md#the-apis-own-configuration).

A build of the API from before 424-449 refuses `OwnConfiguration__Enabled=true` on a hosting platform, and the pins without a project: before a rollback to such a build, set `ownConfigurationEnabled = false` and all three exhibition parameters, and deploy `main.bicep`.

## The clients

`sform` and the admin UI hold no credential of the platform: whatever ships in a tool or a bundle can be read out of it. So the API reads the section `Clients` of its own configuration and answers the public part of it to them.

### The endpoint

`GET internal/v1/clients/configuration`, under the API's base URL. It is internal: it is in no OpenAPI document and in no SDK, and it may change without a new version of the API, as long as the released clients keep working.

```sh
curl -H "X-2S-Client-Key: 2s-client-e424f6210d0ab1435c3a1d64116a8af8" http://localhost:7071/api/internal/v1/clients/configuration
```

```json
{
  "Sform": { "SentryDsn": "https://<key>@<host>/<project>" },
  "AdminUi": { "PostHogProjectToken": "phc_…", "PostHogHost": "https://eu.i.posthog.com", "ShowNotOffered": false }
}
```

- A member that is missing: the platform says nothing, and the client uses its own value. An empty string: turned off. `ShowNotOffered` is a switch: `true` or `false`, and left out when its setting is missing or empty. Without any setting the answer is `{}`, so a new deployment needs no step before its clients work.
- **The client key** is a constant of the code base (`ClientsContract` in `Abstractions.Access`; `app/boot/client-configuration.ts` in the admin UI, which a unit test compares with it). A missing or wrong one gets `401` with `ClientKeyInvalid`. **It protects nothing**: the repository is public, and the key ships in the tool and in the bundle. It keeps casual callers out, so every value of the answer must be fit for anybody to read.
- **Only the listed fields leave the server.** The handler copies them one by one, so a member that somebody adds to the section stays in the API. The options accept only the public kind of each value: a DSN with a public key and no secret part, a project token of PostHog (`phc_…`, never a personal key), an `https` host without a user name, a query or a fragment, and `true`, `false` or nothing for a switch. A document that fails the rules is rolled back as a whole; until it is, the endpoint answers `503` with `ClientsConfigurationUnavailable`, and the clients keep what they have.
- **Before the first read:** a new instance starts its own configuration empty and reads it a few seconds later. Until that read, the endpoint answers `503` with `ClientsConfigurationUnavailable`, `Retry-After: 5` and `no-store`, never `{}`, which the clients would keep (the admin UI for 5 minutes, `sform` for an hour) as the platform's answer. Neither keeps a `503`: the admin UI starts that load with its own values and asks again on the next one, and `sform` keeps what it read before and asks again after 10 minutes. Without the own configuration the app settings are the answer at once.
- **Caching:** the answer comes from memory, without a read of the database, with `Cache-Control: private, max-age=300` and an `ETag`; `If-None-Match` gets `304`.
- **Rate limit:** 60 requests a minute per client address and instance of the API, counted before the key is checked. More get `429` with `RateLimited` and `Retry-After`.

### Setting a value

With the own configuration on (locally, with Aspire), in the platform:

```sh
sform account set -p 42dotnet.main -v default
sform story config set exe.42.storyteller.system -x "Clients.Sform.SentryDsn=https://<key>@<host>/<project>"
```

As above, with an `sform` built from this repository.

In any environment, as settings of the API, which win over the platform: `Clients__Sform__SentryDsn`, `Clients__AdminUi__PostHogProjectToken` and so on. An empty one turns the feature off in the clients, and one that breaks a rule above stops the start of the API. `main.bicep` writes the complete app settings of the Function App and has no parameter for these yet, so one that is set by hand is gone after its next deployment.

### What the admin UI shows

A deployment can turn off [machine kinds and secret levels](#what-the-platform-turns-off). `Clients:AdminUi:ShowNotOffered` decides what the admin UI does with them, for the whole deployment:

| `ShowNotOffered` | What a project doesn't use and the deployment doesn't offer |
| --- | --- |
| `true`, or missing | Shown, disabled, with "This deployment doesn't offer it." |
| `false` | Not shown, together with the settings that belong only to it |

With `false` the settings of a project leave out the credential kind under **Machine authentication**, the level under **Allowed levels**, a box of **Only these machines get secrets** when none of its kinds is offered, the **Certificate authority** card when neither certificate kind is offered, the HSM row of **Key-encryption keys**, and the cards **Bring your own key** and **Recipients (HYOK)**. The page of the organization leaves out the features with **Not offered**.

- **It decides nothing else.** What the deployment offers stays the decision of `MachineAuth:DisabledCredentialKinds`, `KeyValues:DisabledProtections` and the section `Availability`. The API refuses the same requests as before, with `409 FeatureNotOffered`. Once the deployment offers a kind or a level again, the admin UI shows it, with no change of this setting.
- **What a project uses stays visible** with its warning, also with `false`: an enabled kind, an allowed level, a ticked box, a stored customer key, a recipient or an HSM key.
- **What the plan of the organization doesn't include stays visible** too, because the organization could have it ([plans](plans.md)).
- **When the admin UI can't read the features** of the organization, it shows everything.

```sh
sform story config set exe.42.storyteller.system -x "Clients.AdminUi.ShowNotOffered=false"
```

An open tab follows a change at its next page load, once the answer that it keeps is older than 5 minutes.

### The order of the sources

Both clients use the same order, for each setting on its own: the built-in default < the platform < the local configuration.

| Client | Built-in default | Local configuration, which always wins |
| --- | --- | --- |
| `sform` | `ClientConfigurationDefaults` of the tool | `logging.sentryDsn`, `telemetry.postHogProjectToken` and `telemetry.postHogHost` in `app.config.json`, the user secrets of Development, or `SFORM_logging__sentryDsn`, `SFORM_telemetry__postHogProjectToken` and `SFORM_telemetry__postHogHost` |
| Admin UI | For the telemetry none in a build, and `VITE_DEFAULT_*` of `.env.development` in a local run; `ShowNotOffered` is `true` | `sentryDsn`, `posthogProjectToken`, `posthogHost` and `showNotOffered` in `/app-config.json`, then `VITE_SENTRY_DSN`, `VITE_POSTHOG_PROJECT_TOKEN`, `VITE_POSTHOG_HOST` and `VITE_SHOW_NOT_OFFERED` |

A local value that is set but empty turns the feature off, whatever the platform says. For the switch `showNotOffered` only `true` and `false` count: anything else, and an empty value, says nothing.

### When a client asks

Neither client needs the answer: without one, it uses what it read before or its own values, and nothing fails.

- **`sform`** keeps the answer per API address in `client-configuration.cache.json`, next to the stored session. Only the first run against an API waits for it, 2 s at most; a later run uses the cache at once, and reads one that is older than an hour again in the background, for the next run. A failure is tried again after 10 minutes. It asks nobody when all three settings are local, or when `DO_NOT_TRACK` or `SFORM_TELEMETRY_OPTOUT` turns telemetry off.
- **The admin UI** asks next to the sign-in, waits 3 s at most and keeps the answer in `sessionStorage` for 5 minutes. It asks nobody when all four settings are local. In the mock mode the mock API answers, and no telemetry starts there. A deployment names the origins it lets the platform choose in `VITE_TELEMETRY_ORIGINS` ([README](../../../src/Platform/ui.admin/README.md#deployment)): the browser blocks any other.

### Adding a setting

Only when anybody may read it, and never the address of the API or a setting of the sign-in (`v1/auth/configuration` serves those). It needs a field in `ClientConfiguration` and `ClientOptions`, a rule in `ClientsOptionsValidator`, a line in both `PublishSform` and `PublishAdminUi` of `InternalClientsHttp`, and a local override in the client. A setting of the admin UI alone goes into `AdminUiClientConfiguration`, `AdminUiClientOptions` and `PublishAdminUi`, so the API never publishes it for `sform`. Keep the option of a switch a text, as `ShowNotOffered` is, and let the validator check it: a text that the binder can't turn into a boolean would fail the requests for the whole section instead of rolling back the document.
