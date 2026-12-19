# The Platform's Own Configuration

The 2S Platform reads its own configuration from the platform, one part at a time, through the same packages a customer uses. It is the everyday proof that the core concepts work for a real application: a key in the hierarchy, inheritance, the [.NET configuration provider](configuration-provider.md), machine access, conditional reads and the live refresh.

| Part | Reads its configuration from the platform | How |
| --- | --- | --- |
| Storyteller API (`Api.Functions`) | Locally (Development only), through the Aspire host | The provider, with a deferred startup and the sections of the API |
| MCP server | Not yet (phase 3) | – |
| DbCreator | Not yet (phase 4) | – |
| Scheduler and Supervisor | Not yet (phase 5) | – |
| `sform` and the admin UI | Open: they run on the machines of end customers, where a machine credential is not safe | – |

The plan and its phases: [The Platform Uses Its Own Configuration](specs/2026-12-01%20The%20Platform%20Uses%20Its%20Own%20Configuration.md).

## The API

The API reads its own configuration from itself: the provider calls the API's resolved read of a configuration of the project `42dotnet.main`, as a customer's application calls it.

### The configuration

`STORYTELLER_KEY` names it. The Aspire host uses the execution `@42dotnet.main.default.exe.42.storyteller.system`, which the built-in data set [`core`](data-sets.md) seeds into every database:

| Annotation | What it holds for the API |
| --- | --- |
| `rst.storyteller` | What every deployment of the API shares |
| `exe.42.storyteller.system` | What is this deployment's own, such as its exhibition |

The effective document of the execution merges its ancestors (`sbt.42`, `rst.storyteller`, `usg.42.storyteller`, `cnt.42.system`) and the type templates of the view. `cnt.42.system` holds `IsSystem`, `Number` and `Text`, which the API does not take (see [Sections](#sections)).

### Sections

The API takes only these top-level sections of the document; the provider leaves every other member out and logs its name at Information:

| Section | Settings | Consumed by |
| --- | --- | --- |
| `Exhibition` | `Organization`, `Project`, `Owner` ([the exhibition](access.md#exhibition)) | `ExhibitionHttp`, through `IOptionsMonitor`, once per invocation |

`OwnConfigurationEntryPoint.Sections` (`Api.Functions/src/OwnConfiguration/`) is the list. A section is added only when:

1. its consumers follow a change: `IOptionsMonitor<T>` (or a read of `IConfiguration` when it is needed), with `ValidateOnStart`, so a document that fails the validation is rolled back instead of applied;
2. every key in it is safe for any writer of the configuration's chain to set (see [Trust](#trust)). `Exhibition` is the exception of phase 1, which is why the own configuration runs in Development only until phase 2 pins its owner and organization in the app settings.

These never become sections: `Auth`, `MachineAuth`, `Kestrel`, `AllowedHosts`, `Sentry`, `AzureKeyVaults`, `KeyValues`, `ConditionalReads` and the retentions of the audit trails. Settings that are read while the services are registered (the provider of users, the vaults, Sentry) cannot follow the platform anyway.

### Turning it on

| Variable | Value |
| --- | --- |
| `OwnConfiguration__Enabled` | `true`; unset or `false` turns it off, any other value stops the start. Only in the environment `Development`: in any other, `true` stops the start |
| `STORYTELLER_ENDPOINT` | The API's own base URL, `/api` included |
| `STORYTELLER_KEY` | The full key of the configuration |
| `STORYTELLER_API_KEY` (or another [credential](configuration-provider.md#credentials)) | A machine of `42dotnet.main`; required by a Release build |
| `STORYTELLER_REFRESH_INTERVAL` | Optional: 30 s by default |

- **An explicit switch.** `sform` reads the same `STORYTELLER_*` variables, so a developer's shell never turns the API's own configuration on.
- **Wrong settings stop the start**, as other wrong app settings do: the switch on without a key or an endpoint, or, in a Release build, without a credential (it would read anonymously and get `401` at every poll).
- **Not taken:** `STORYTELLER_CACHE_DIR` (the API keeps no disk cache, which would be applied at every start) and `STORYTELLER_OPTIONAL` (it means nothing to a deferred source). The mode is always `resolved`.

### The order of the sources

The platform < the environment variables (the app settings, and locally `local.settings.json`) < the command line < the user secrets of Development. An app setting always wins over the platform, so it stays the way to override a value, and setting a section in one place only avoids a mix of the two.

### The startup

The source starts [deferred](configuration-provider.md#deferred-startup): the API never waits for its own answer, and no answer of the platform can stop it.

1. `Build()` reads nothing. Until the first read, the API serves the values of its other sources.
2. When the host has started (the worker is connected to the Functions host, and `ValidateOnStart` has run), `AddStorytellerConfiguration()` starts the first read. A lone instance answers its own read: the Functions host holds the request until the worker serves it. The provider tries each attempt for 5 s, three times again within `ReadTimeout`, and the poll after it covers a slower start.
3. Then it polls every `RefreshInterval`. A changed document reaches `IOptionsMonitor` at once; a failed read keeps what is applied and logs a warning.

### Credentials

- **A Debug build** (`DEV_AUTH`, a run of the Aspire host in Debug) serves the read without a credential, as the actor `System`, which has secret rights: a local self-read gets the secret values of the whole chain from the server, into memory only. It does not prove the machine access.
- **A Release build** needs a machine of `42dotnet.main` with exactly `Configuration.Read`, restricted to the key, without `Secrets.Read` and without a certificate:

  ```sh
  sform account set -p 42dotnet.main -v default
  sform account machine create -a exe.42.storyteller.system --scope configuration-read
  ```

  Without `Secrets.Read` a secret binding comes back as its `@…` text, which the provider applies as written with a warning, and the read never fails on withheld secrets. The document of the API needs no secrets.

### Trust

Writing the effective configuration of the API's key chooses the API's sections, today its exhibition. That is why the own configuration runs in Development only for now. The writers are:

- the Contributors and above of `42dotnet.main`, through the configurations of `rst.storyteller`, `sbt.42`, `usg.42.storyteller`, `cnt.42.system` and `exe.42.storyteller.system`;
- the writers of the view's templates of those types, and an Administrator's view import;
- machines with `Configuration.Write`, `Template.Write` or `Configuration.Transfer` in the project.

The checks of the exhibition (its owner is the project's only Owner or Administrator) do not stop a writer who names their own project and account, nor one who names any other project whose only Owner they know (an account id shows in member lists and audit stamps), in any organization: every signed-in user is then offered that project with its description, and may join it as a `Reader`. The joined users stay `Readers` after the document is changed back. So keep the members of `42dotnet.main` to the operators of the deployment, and give the project no writing machine. The platform's history and audit of the configuration name every writer, and the access audit records every join ("Joined the exhibition."). Phase 2 pins the owner and the organization in the app settings, so the platform chooses only a project of the operator's organization that the operator owns.

### Locally, with Aspire

The [Aspire host](../Aspire.Host/local-development.md) wires the API to itself with the [Storyteller integration](aspire.md):

- the resource `storyteller`, pointed at `http://127.0.0.1:<port of api-functions>/api` with the view `42dotnet` / `main` / `default`;
- `api-functions` with `WithReference(storyteller)`, `WithExecution("42", "storyteller", "system")` and `OwnConfiguration__Enabled=true`;
- a machine only when the AppHost's user secret `Parameters:storyteller-api-key` is set; otherwise the Debug API reads as `System`;
- in a Release run of the host, which starts a Release API that needs the machine, only with that user secret: without it the own configuration stays off.

Start `db-creator` once: until it has seeded `core`, the API's reads answer `404`, which it logs at every poll. Then set the exhibition in the platform and watch the API take it within a poll:

```sh
sform account set -p 42dotnet.main -v default
sform story config set exe.42.storyteller.system -x "Exhibition.Organization=fourth-wall" -x "Exhibition.Project=toons-and-tyrants" -x "Exhibition.Owner=<account id>"
```

The project must exist and be owned by that account, as for the app settings: see [The exhibition](../development.md#the-exhibition). The API's log shows "Applied version … of the configuration @42dotnet.main.default.exe.42.storyteller.system", and `GET v1/access/exhibition` offers the project from the next request.

### In a deployment

Not yet: the API refuses `OwnConfiguration__Enabled=true` outside `Development`. Phase 2 adds the app settings, the machine and its key in the vault, and moves the exhibition of production from the app settings into the platform, with its owner and organization pinned in the app settings.
