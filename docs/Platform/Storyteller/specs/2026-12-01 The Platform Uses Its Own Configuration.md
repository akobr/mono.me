# The Platform Uses Its Own Configuration

Linear: [424-368](https://linear.app/424fun/issue/424-368/use-its-own-configuration)

## Problem

The 2S Platform stores the configuration of other people's applications, but none of its own parts reads its configuration from the platform. The API, `sform`, the MCP server and the admin UI take every setting from app settings, `local.settings.json`, user secrets or committed JSON files. So nothing proves, every day, that the core concepts work for a real application: a key in the hierarchy, inheritance, the .NET configuration provider, machine access, conditional reads and the live refresh.

The platform should use its own configuration, one part at a time. The API comes first: it is a .NET application that can use the provider package `42.Platform.Storyteller.Configuration` like any customer. The local Aspire host should wire it with the Aspire integration `42.Platform.Storyteller.Aspire.Hosting`, as a customer's AppHost does. `sform`, the MCP server and the admin UI follow in later phases; the admin UI first needs TypeScript packages of its own (a follow-up work item).

This spec plans all the phases and details the first one, the bare minimum: the API reads its own configuration from the platform, and one section of its settings follows it live.

The API reading itself raises two problems that a customer's application does not have. Both are gaps of the provider, so the first phase closes them in the package, not in the API:

1. **The API cannot answer its own startup read.** The provider reads the platform in the first `Load()`, synchronously, inside `HostBuilder.Build()`. The Functions worker is not serving then, so the read waits for itself until `ReadTimeout`. Worse, an answer that is not transient (a `404` for a deleted key, a `401` for a deleted machine) stops a required or optional provider at its start. A warm instance could give such an answer to a new one, so a mistake in the platform's data would stop every new instance of the API, and the API is the only way to fix that data.
2. **The document reaches the whole configuration of the API.** The provider puts every member of the document at the root of `IConfiguration`. The effective document of a key merges its ancestors and the type templates, so whoever can write any of them could set any setting of the API that the app settings leave unset, security settings included (for example `MachineAuth:Federation:AllowPrivateNetworks`, or the limits of the token exchange). The API must take only the sections it means to take.

## Current State

### The .NET configuration provider

`src/Libraries/Platform/Storyteller/Configuration` (package `42.Platform.Storyteller.Configuration`, docs `docs/Platform/Storyteller/configuration-provider.md`).

- `IConfigurationBuilder.AddStoryteller(configure)` (`StorytellerConfigurationBuilderExtensions.cs:15-47`) reads the options and the `STORYTELLER_*` variables and validates them at the call (`Settings/SettingsReader.cs:35-82`). `STORYTELLER_ENDPOINT` and `STORYTELLER_KEY` are required. The source goes before the last unprefixed environment-variables source (`SourcePlacement.BeforeEnvironmentVariables`), so environment variables and everything after them win over the platform.
- The first `Load()` runs the startup synchronously (`Engine/StorytellerConfigurationEngine.cs:325-338`), bounded by `ReadTimeout` (30 s). In `RunStartupAsync` (`:610-761`) a transient failure starts from a usable cache entry, or empty with `Optional`; any other failure (`400`, `401`, `403`, `404`, `422`, withheld secrets, an invalid document) throws, also with `Optional`. After the startup the timer polls every `RefreshInterval` (30 s, `ArmTimer` `:481-512`). A failed refresh keeps the applied snapshot and logs a warning (`:887-896`); it never throws.
- Step 3 of every run, `ContentApplication.ApplyAsync` (`Engine/ContentApplication.cs:13-75`), flattens the whole content with `DocumentFlattener.Flatten`, then resolves the secret references of every string value. There is no prefix and no filter: the keys land at the root of `IConfiguration`, exactly as the JSON nests.
- A reload notifies `IOptionsMonitor<T>`, which rebinds on that thread; a rebind that throws (a failed validation) rolls the document back to the confirmed snapshot (`configuration-provider.md`, "Rebind errors").
- `AddStorytellerConfiguration()` registers the refresher and `StorytellerLoggingHandover` (`Container/StorytellerLoggingHandover.cs`), which hands the container's logger factory to the engines at the start of the host and reports a degraded start then (`StorytellerConfigurationEngine.cs:343-381`).
- The variables come from the process environment only: the hook `StorytellerConfigurationOptions.GetEnvironmentVariable` is internal, a test seam (`StorytellerConfigurationOptions.cs:66-68`). An option left blank in code falls back to its variable, so an application cannot turn a variable off.
- `Host.StartAsync` validates the options of `ValidateOnStart` (`IStartupValidator`, which creates their `IOptionsMonitor<T>`) before it runs the hosted services, so a document applied before that is confirmed without any rebind.

### The API

`src/Platform/Storyteller/Api.Functions`.

- It references only `ConfigurationFormats` of the provider's family (`Api.Functions.csproj:62`). No `STORYTELLER_*` variable is read by its source.
- `Program.cs:31-209` builds a `new HostBuilder()` with `ConfigureFunctionsWebApplication` (which adds the environment variables as an app configuration source), `ConfigureAppConfiguration` (user secrets in Development, `:57-64`) and `ConfigureServices`. Several settings are read while the services are registered (`Sentry:Dsn`, `Auth:*`, `AzureKeyVaults:*`, `KeyValues:Protection:*`), and every other one is bound into `IOptions<T>`, computed once at its first use. No consumer uses `IOptionsMonitor<T>`, so no value changes while the process runs.
- **The exhibition** (`Exhibitions/ExhibitionOptions.cs`, `ExhibitionEntryPoint.cs`, `V1/ExhibitionHttp.cs`; docs `access.md#exhibition`) is the API's only plain runtime setting that production sets: `Exhibition:Organization`, `Project` and `Owner`, all three or none, validated with `ValidateOnStart`. Production sets them as app settings from `prod.bicepparam` (`modules/functions.bicep:268-274`); a local API from user secrets (`development.md#the-exhibition`). `ExhibitionHttp` copies `IOptions<ExhibitionOptions>.Value` in its constructor (`ExhibitionHttp.cs:45-55`).
- A Debug build (`DEV_AUTH`, every local run through Aspire) serves a request without any credential as the actor `System`; machines are checked in every build (`Security/HttpRequestDataExtensions.cs:118-132, 554-598`).
- A machine reads the effective and the resolved configuration with `Configuration.Read` (`V1/ConfigurationHttp.cs:123, 181`).
- The workflow of its unit tests, `.github/workflows/Platform.Storyteller.Api.Functions.UnitTests.yml`, runs on changes of `ConfigurationFormats` but not of the provider `Configuration`.

### The platform's own data

The built-in data set `core` (`DbCreator/src/data-sets/core`), which every run of `2sInitDb` seeds into `42dotnet` / `main` / `default` (locally the `db-creator` resource, in production the cookbook), already holds the platform's annotations: the subject `sbt.42`, the context `cnt.42.system`, the responsibilities `rst.storyteller`, `rst.supervisor` and `rst.scheduler`, their usages and the executions `exe.42.{storyteller|supervisor|scheduler}.system`. Its only configuration is `cnt.42.system` (`{"IsSystem": true, "Number": 42, "Text": "system"}`), which the effective configuration of `exe.42.storyteller.system` inherits.

### The Aspire host

`src/Platform/Aspire.Host/src/AppHost.cs:89-99` starts the API as `api-functions` on the fixed port 7071, unproxied. The host does not reference `42.Platform.Storyteller.Aspire.Hosting`; `docs/Platform/Storyteller/aspire.md:182` says so. The integration offers `AddStoryteller(name, endpoint)` with an endpoint reference of a project of the same host, `WithView`, `WithApiKey(parameter)`, `WithReference` (the `STORYTELLER_*` variables, the other names masked) and `WithExecution(subject, responsibility, context)` (`StorytellerResourceBuilderExtensions.cs`). A resource without a credential passes no credential variable.

### The other parts

- `sform` builds a bare `HostBuilder` on every run from `app.config.json`, `sform.settings.json`, user secrets in Development and `SFORM_*` variables (`Cli/src/Startup.cs:103-132`). Its settings that could come from the platform (the sign-in client, the Sentry DSN, the PostHog token) are needed before a sign-in, and a user's or a machine's credential belongs to a customer's project, so they need a public channel; the anonymous `GET v1/auth/configuration` is one already (`AuthConfigurationHttp.cs`).
- The MCP server (`Storyteller/Mcp`) is an ASP.NET Core application on `IHostApplicationBuilder` with the Aspire service defaults; it calls the API through `Storyteller:BaseUrl`.
- The admin UI reads `/app-config.json`, written per deployment.

## Proposed Changes

The work is delivered in phases, one part of the platform per phase. Phase 1 is detailed below (sections 1-7); the later phases are outlined in section 8 and get their own specs or reviews when they start.

| Phase | Part | What it delivers |
|---|---|---|
| 1 | API (local) | The provider gains a deferred startup, sections and a public variable hook; the API reads its own configuration when it is turned on; the exhibition follows it live; the Aspire host wires the API to itself |
| 2 | API (production) | The deployment's app settings, a machine and its key in the vault, the exhibition moved from the app settings to the platform with its owner pinned, the runbook |
| 3 | MCP server | Its settings from the platform through the provider and the Aspire integration |
| 4 | DbCreator | The internal tool of the operators: its settings from the platform, deferred and optional, with its bootstrap settings (Cosmos DB, the vault) kept local |
| 5 | Scheduler and Supervisor | The backend services, through the provider and their executions `exe.42.scheduler.system` and `exe.42.supervisor.system` of the set `core` |
| – | `sform` and the admin UI | Open: client applications run on the machines of end customers, where a machine credential is not safe; to be discussed |

### 1. Deferred startup of the provider

1. **`StorytellerStartup`** (new, `Configuration/src/StorytellerStartup.cs`, namespace `_42.Platform.Storyteller.Sdk.Configuring`):

   ```csharp
   public enum StorytellerStartup
   {
       // The first Load() reads the platform, within ReadTimeout: today's behaviour.
       Blocking = 0,

       // The first Load() does not wait for the platform: it starts from the cache entry, or empty. The first read
       // runs when the host has started (AddStorytellerConfiguration()), or at the first refresh, or when the
       // application calls TryRefreshAsync. No answer of the platform fails the start.
       Deferred,
   }
   ```

2. **`StorytellerConfigurationOptions.Startup`** (`StorytellerStartup?`): `Blocking` when unset; an undefined value is refused like an undefined `Placement`. Set in code only; this phase adds no variable. `StorytellerSettings.Startup` carries it for the provider; the document service (`ReadForDocuments`, also used by Hosting) always gets `Blocking`.
3. **The startup of a deferred source** (`RunStartupAsync`): no request. With a cache directory, the cache entry of the identity is used when it applies, as after a transient failure of a blocking start (a plain entry too); any failure to read or apply it, its timeout included, starts empty. Only a stopped engine throws. No failure is recorded (`ConsecutiveFailures` `0`, `LastError` `null`), `Optional` has no effect, and the timer is armed as after any startup: the first poll comes after `RefreshInterval`, none when it is zero.
4. **The first read at the start of the host.** `StorytellerLoggingHandover`, which `AddStorytellerConfiguration()` registers, starts the first read of every deferred engine in `StartedAsync`, without waiting for it: after `Host.StartAsync` has validated the options of `ValidateOnStart` (so their monitors exist and a document that does not bind is rolled back, not confirmed) and after the other hosted services have started (for the Functions worker, its connection to the Functions host, so the API can answer its own read). It is `TryRefreshAsync()` of an engine whose first read has not finished (`Startup` is `Deferred`, `LastError` is `null` and the origin is not `Platform`). The read is a refresh run like any other: a document is applied and notified, a failure of any class is recorded in the status and logged as a warning, and the timer polls every `RefreshInterval` after it. Without `AddStorytellerConfiguration()` the first read comes with the first poll, or when the application calls `TryRefreshAsync`; the docs say that a deferred source belongs with `AddStorytellerConfiguration()`.
5. **Logging.**
   - `UseLoggerFactory` (the handover's `StartingAsync`) logs no degraded warning for an engine whose first read has not finished (the condition of item 4). It logs at Information instead: "Started the configuration {Key} without waiting for the platform ({Origin}); its first read runs when the host has started." The warnings it replays come from the confirmed snapshot, not from a swapped one that may still be rejected.
   - `Confirm` logs at Information when the origin turns to `Platform` and the data did not change (an empty document, or one whose sections hold what the cache or the app settings held): "Loaded the configuration {Key}, version {Version}, from the platform." Today it logs only a change of the data.
   - A failed refresh while nothing from the platform is applied says so ("nothing from the platform is applied yet") instead of "the configuration {Key} stays applied".
6. **What does not change**: `TryRefreshAsync`, `SwitchKeyAsync`, the placement, the cache writes and the rollback of a document that does not bind. A restart of the engine (the last root disposed, then a new `Build()`) arms the timer as today; a deferred first read that was still running is then made by the first poll.

### 2. Sections of the document

1. **`StorytellerConfigurationOptions.Sections`** (`IReadOnlyCollection<string>?`): the top-level members of the document that reach `IConfiguration`. `null` (the default) takes the whole document. Set in code only.
2. **Validation** in `SettingsReader.Read`, for the provider only (`ReadForDocuments` sets none): at least one name; no `null`, blank or padded name, and no `:`. `StorytellerSettings.Sections` is a frozen copy compared with `StringComparer.OrdinalIgnoreCase`, as `IConfiguration` keys are, so duplicates collapse and a later change of the caller's list changes nothing. A failure throws `StorytellerConfigurationException` at `AddStoryteller`, like every other option.
3. **Where it applies**: in step 3, in the engine's one wrapper `ApplyContentAsync`, which every path uses: the startup, a cache entry, the `200` of a refresh or a switch, and the `304` that resolves secrets again. `ContentApplication.ApplyAsync` takes `IReadOnlySet<string>? sections` (the document service passes `null`). When the content is an object, a new static `DocumentSections.Select` gives a copy that holds only the top-level members whose names match a section; with nothing left out it returns the content itself. The members left out are neither flattened, validated nor resolved by the provider. Content that is not an object is refused as today. The server's document stays whole: the cache keeps it as it came, and `IStorytellerDocuments` and Hosting read whole documents. In the resolved mode the server still evaluates the bindings of the whole document before the provider selects from it, so the sections limit what the application takes, not what its machine may read.
4. **`WarnUnboundBindings`** checks only the selected content, so it names no path of a member left out.
5. **Logging of the members left out**: `DocumentSections.LeftOut` gives their names, in document order, at most 20 and printed through `JsonPaths`, with their count. The engine logs them at Information, names only, when a document is applied at a startup or when the document of a confirmed snapshot is a new one (a `200`; a `304`, a secret rotation and a rollback keep the document and log nothing): "The configuration {Key} has {Count} top-level members outside the sections of the source, which are left out: {Members}." `UseLoggerFactory` replays it for a startup that logged before any logger existed.

### 3. A public variable hook

`StorytellerConfigurationOptions.GetEnvironmentVariable` becomes public: "The source of every `STORYTELLER_*` variable, the credential's included; `Environment.GetEnvironmentVariable` when unset." An application can then read the variables from elsewhere (its `IConfiguration`, a test dictionary) or turn single variables off. The SDK's `StorytellerCredential.FromEnvironment(getVariable)` and `StorytellerVariableReader(getVariable)` already take such a function.

### 4. The API reads its own configuration

1. **Reference**: `Api.Functions.csproj` references `src/Libraries/Platform/Storyteller/Configuration/src/Configuration.csproj`.
2. **`Api.Functions/src/OwnConfiguration/OwnConfigurationEntryPoint.cs`** (new, namespace `_42.Platform.Storyteller.Api.OwnConfiguration`):

   ```csharp
   public static class OwnConfigurationEntryPoint
   {
       // Turns the API's own configuration on: true or false, unset is false.
       public const string EnabledVariable = "OwnConfiguration__Enabled";

       // The sections of the API's settings that its own configuration may set; every other member of the document is
       // left out. A section is added only when its consumers follow a change (IOptionsMonitor, ValidateOnStart) and when
       // every key in it is safe for any writer of the configuration's chain to set. Never: Auth, MachineAuth, Kestrel,
       // AllowedHosts, Sentry, AzureKeyVaults, KeyValues, ConditionalReads or the retentions of the audit trails.
       public static readonly IReadOnlyList<string> Sections = [ExhibitionOptions.SectionName];

       public static IConfigurationBuilder AddOwnConfiguration(this IConfigurationBuilder builder, Func<string, string?>? getVariable = null);
   }
   ```

   - **Turned on explicitly**, by `OwnConfiguration__Enabled=true` (the Aspire host; the app settings in phase 2). A developer's `STORYTELLER_*` variables for `sform` never turn it on. A value that is not `true` or `false` stops the start.
   - **The options**: `Startup = Deferred`, `Sections = Sections`, `Mode = Resolved`, and `GetEnvironmentVariable = getVariable` with `STORYTELLER_CACHE_DIR` and `STORYTELLER_OPTIONAL` hidden: the API keeps no disk cache (a cached document would be applied at every start), and `Optional` means nothing to a deferred source. `STORYTELLER_ENDPOINT`, `STORYTELLER_KEY`, `STORYTELLER_REFRESH_INTERVAL` and the credential come from the variables. The order of the sources is: the platform < the environment variables (the app settings) < the command line < the user secrets of Development, so the app settings stay the override that always wins.
   - **Turned on without what it needs**, it stops the start, as app settings that are wrong: no key or no endpoint (`AddStoryteller` validates them), and, in a build without `DEV_AUTH` (Release), no credential variable (`StorytellerCredentialVariables.Read(getVariable)` is `null`), which would poll anonymously and get `401` forever.
3. **`Program.cs`**: `ConfigureAppConfiguration` calls `configuration.AddOwnConfiguration()` after the user secrets; `ConfigureServices` calls `services.AddStorytellerConfiguration()` (the handover, which starts the first read; with no Storyteller source it finds no engine and does nothing).
4. **Which configuration**: `STORYTELLER_KEY` names it. The convention, used by the Aspire host, is the execution `@42dotnet.main.default.exe.42.storyteller.system` of the `core` set: the responsibility `rst.storyteller` holds what every deployment of the API shares, and the execution what is this deployment's own. Its effective document also inherits `cnt.42.system`, whose members the sections leave out (and the log names).
5. **Credentials**: a Debug build serves the read without a credential, as the actor `System`, which has secret rights, so a local self-read gets the secret values of the whole chain from the server (into memory only; the API keeps no cache). A Release build needs a machine of `42dotnet.main` with exactly `Configuration.Read`, restricted to `exe.42.storyteller.system`, without `Secrets.Read` and without a certificate: `sform account machine create -a exe.42.storyteller.system --scope configuration-read`. Without `Secrets.Read` a secret binding comes back as its `@…` text and the read never fails on withheld secrets. Phase 2 gives it as `STORYTELLER_API_KEY`.

### 5. The exhibition follows the platform

1. **`ExhibitionHttp`** takes `IOptionsMonitor<ExhibitionOptions>?` instead of `IOptions<ExhibitionOptions>?` and reads `CurrentValue` once, in its constructor. The worker creates the class for every invocation, so a changed exhibition applies to the next invocation, and one request checks and joins the same exhibition. When `CurrentValue` throws `OptionsValidationException` (a rebind failed and its rollback has not finished), the constructor logs a warning that names the settings and treats the exhibition as not offered.
2. **`ExhibitionEntryPoint`** is unchanged: `ValidateOnStart` makes `Host.StartAsync` create the monitor before the first read (section 1.4). A document whose exhibition fails the validation (one or two of the three, an invalid name, a padded owner) throws in the rebind, and the provider rolls it back: the exhibition keeps its last valid value, and the provider logs that the document did not bind.
3. **Data**: the exhibition belongs to a deployment (its owner is an account of that deployment), so no data set carries it. It is set in the execution's configuration, for example, in the project `42dotnet.main`, `sform story config set exe.42.storyteller.system -x "Exhibition.Organization=fourth-wall" -x "Exhibition.Project=toons-and-tyrants" -x "Exhibition.Owner=<account id>"`. App settings of the same names still win, one by one, so the three are set in one place.
4. **Trust boundary**: writing the effective configuration of the API's key chooses the exhibition. The writers are the Contributors and above of `42dotnet.main` (the configurations of `rst.storyteller`, `sbt.42`, `usg.42.storyteller`, `cnt.42.system` and `exe.42.storyteller.system`), the writers of the view's templates of those types, an Administrator's view import, and machines with `Configuration.Write`, `Template.Write` or `Configuration.Transfer` there. The API's checks (the owner is the project's only Owner or Administrator) do not stop a writer who names their own project and account, or another single-owner project. In phase 1, which runs locally, that is acceptable; `own-configuration.md` states it: keep the members of `42dotnet.main` to operators and give it no writing machine. The platform's own history and audit of the configuration name every writer. Phase 2 pins the owner and the organization in the app settings before production moves its exhibition.

### 6. The Aspire host wires the API to itself

1. **Reference**: `Aspire.Host.Platform.csproj` references `src/Libraries/Platform/Storyteller/Aspire.Hosting/src/Aspire.Hosting.csproj` with `IsAspireProjectResource="false"`, as the playground's AppHost does.
2. **`AppHost.cs`**, after `api-functions`, in run mode only (a manifest would get a loopback endpoint):

   ```csharp
   if (builder.ExecutionContext.IsRunMode)
   {
       // 127.0.0.1, not localhost: a .NET client of localhost waits for the IPv6 attempt on every new connection.
       var storyteller = builder.AddStoryteller("storyteller", $"http://127.0.0.1:{apiFunctions.GetEndpoint("http").Property(EndpointProperty.Port)}/api")
           .WithView("42dotnet", "main");

       // A machine is optional: a Debug API serves the read without one. With the user secret
       // Parameters:storyteller-api-key, the API reads as that machine, as in production.
       if (!string.IsNullOrWhiteSpace(builder.Configuration["Parameters:storyteller-api-key"]))
       {
           storyteller.WithApiKey(builder.AddParameter("storyteller-api-key", secret: true));
       }

       apiFunctions
           .WithReference(storyteller)
           .WithExecution("42", "storyteller", "system")
           .WithEnvironment("OwnConfiguration__Enabled", "true");
   }
   ```

   The Storyteller resource is not a process and is `Running` at once, and `WithReference` adds no wait, so the self-reference makes no cycle. `db-creator` is started by hand: until it has seeded `core`, the API's reads answer `404`, which the API logs at every poll.
3. `STORYTELLER_MODE`, `STORYTELLER_REFRESH_INTERVAL`, `STORYTELLER_OPTIONAL` and `STORYTELLER_CACHE_DIR` are not masked by `WithReference`; the API sets the mode itself and hides the cache and optional variables, so only a refresh interval of the host's shell reaches it.

### 7. Documentation, CI and tests

1. **Documentation**:
   - `docs/Platform/Storyteller/configuration-provider.md` and the public `docs/42for.net/platform/documentation/configuration.md`: `Startup`, `Sections` and `GetEnvironmentVariable` in the options; the deferred startup in the startup and failure rules; the sections in the key mapping.
   - New `docs/Platform/Storyteller/own-configuration.md`: which parts read their configuration from the platform, the key, the sections and how a section is added, the order of the sources, the credentials, the trust boundary, the Aspire wiring, how to check it, and the phases to come.
   - `docs/Platform/Storyteller/access.md#exhibition`, `docs/Platform/development.md#the-exhibition` and `docs/Platform/Aspire.Host/local-development.md`: the exhibition can be set in the platform; the `storyteller` resource; `db-creator` first.
   - `docs/Platform/Storyteller/aspire.md:182`: the platform's AppHost uses the integration now.
   - `CLAUDE.md`: the API, the provider and the Aspire host.
2. **CI**: `Platform.Storyteller.Api.Functions.UnitTests.yml` also runs on changes of `src/Libraries/Platform/Storyteller/Configuration/**`; `docs/github/workflows.md` says so.
3. **Tests of the provider** (`Configuration/test`):
   - settings: `Startup` defaults to `Blocking` and refuses an undefined value; `Sections` refused when empty, with a `null`, blank or padded name or with `:`, copied so that a later change of the list changes nothing; the document service ignores both; `GetEnvironmentVariable` is the source of every variable;
   - deferred: `Build()` returns with no request, empty or from a cache entry, and with no error in the status; a host started with `AddStorytellerConfiguration()` makes the first read in `StartedAsync`, not before, and an `IOptionsMonitor` sees the document; a document that fails `ValidateOnStart` and arrives after the start is rolled back without stopping the host; a `404` of the first read is not thrown and is in the status; the handover logs the Information line, not the degraded warning, before the first read, and exactly one degraded warning after a failed one; with `RefreshInterval` zero the handover's read still happens;
   - sections: only the named top-level members reach `IConfiguration`, ignoring case; a `200` that changes only a member left out raises no reload; a reference in a member left out is never resolved, also at a secret rotation; the left-out names are logged once per new document, capped and without values; an all-left-out document turns the origin to `Platform` and logs it; `IStorytellerDocuments` returns the whole document.
4. **Tests of the API** (`Api.Functions/test`):
   - `AddOwnConfiguration` adds nothing without `OwnConfiguration__Enabled=true`, also with `STORYTELLER_*` set; refuses a value that is not a boolean; with it, a Storyteller source goes before the environment variables with `Sections` exactly `["Exhibition"]`, `Build()` returns at once against an endpoint that does not answer, and the configuration holds no `Exhibition`; a key without an endpoint stops the build; in a Release build no credential stops it;
   - a document holding `Auth`, `MachineAuth`, `AllowedHosts`, `Kestrel` and `ConditionalReads` next to `Exhibition` puts only `Exhibition` into the configuration;
   - `ExhibitionHttp` takes the monitor's value once per invocation: a change applies to the next instance, and one request checks and joins the same exhibition; a monitor that throws `OptionsValidationException` gives no exhibition.

### 8. Later phases (outline)

1. **Phase 2, the API in production.**
   - `functions.bicep` gets `OwnConfiguration__Enabled`, `STORYTELLER_ENDPOINT` (the API's own public URL), `STORYTELLER_KEY` and `STORYTELLER_API_KEY` as a Key Vault reference, all left out unless a parameter is set. A federated machine on the Function App's managed identity is the alternative to a long-lived key.
   - The exhibition: `Exhibition:Owner` and `Exhibition:Organization` stay app settings (pinned), so the platform chooses the project only inside the operator's organization; `ExhibitionOptions` then reads an owner without a project as "no exhibition yet". All `Exhibition__*` app settings the platform takes over are removed in one step.
   - The runbook creates the machine (`--scope configuration-read`, restricted to the key), stores its key in the vault, keeps `42dotnet.main` to operators with no writing machine, and shows how to find joins of a bad window (the access audit's "Joined the exhibition.").
   - Every instance polls its own URL every 30 s (about 2,880 requests a day each), which the telemetry should sample or filter.
2. **More sections of the API**, alongside the phases below. The plain runtime settings that can follow a change (the invitations, the limits of the view transfers) move their consumers to `IOptionsMonitor` and join `Sections`, never the retentions of the audit trails. The tenant-isolation harness (`TripwireServiceProvider`) gets a case for `IOptionsMonitor<>`. The `core` set seeds `rst.storyteller` with their defaults, with a schema of the API's document.
3. **Phase 3, the MCP server.** The provider through `builder.AddStoryteller()` of Hosting, a machine of its own, and the Aspire integration in the host.
4. **Phase 4, DbCreator.** An internal tool run by an operator who holds the deployment's secrets, so a machine key is acceptable. It creates the database, so on a fresh deployment there is nothing to read yet: its source is deferred and optional, and its bootstrap settings (the Cosmos DB connection, the vaults) stay local.
5. **Phase 5, the Scheduler and the Supervisor.** The backend services read their executions `exe.42.scheduler.system` and `exe.42.supervisor.system` of the set `core`, with machines of their own.

`sform` and the admin UI are left open (decided 2026-12-02). They run on the machines of end customers, where a machine credential of the platform's own project could be extracted, so they never read the platform's configuration as a machine. What they need is public (the sign-in client, the Sentry DSN, the PostHog token); whether it comes from an anonymous answer of the API filled from its own configuration, or stays in `app.config.json` and `app-config.json`, is still to be discussed.

### Alternatives considered

- **An in-process read** of the API's own document through `IConfigurationService`, without HTTP: no self-call and no credential, but it would not use the package, the machine access or the conditional reads, which is what this work should prove.
- **`Optional` with a short `ReadTimeout`**: every cold start of a lone instance waits for that timeout, and a `404` or `401` from a warm instance still stops the start.
- **The first deferred read at once, at `Load()`**: a warm instance can answer before `Host.StartAsync` has created the monitors, so a document that does not bind is confirmed, and then `ValidateOnStart` stops the start: problem 1 again.
- **A section prefix** (the whole document under `Storyteller:`): it would keep the document away from the API's keys, but the API would need a second binding for every section, and the left-out content would still be resolved.
- **Filtering in the API** with a wrapping source: the refresher and the logger handover find Storyteller sources by their type, so a wrapper would hide the source from both.
- **Turning it on by `STORYTELLER_KEY`**: `sform` reads the same variables, so a developer's shell would turn it on or stop the API.

### Risks

- A Debug API serves the read without a credential, so a local run does not prove the machine access; phase 2 does, and the optional API key of the Aspire host lets a developer check it.
- Until the first read answers, a deferred API serves the values of its app settings. A lone instance reads itself once its worker is connected; if the Functions host is still loading the functions, it holds the request (or answers `503`), the provider tries an attempt for 5 s and three times again within `ReadTimeout`, and the poll after it covers a slower start (at worst about a minute).
- A document member outside the sections is ignored; the Information log names it.
