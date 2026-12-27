# Running the Exhibition Playground Locally

The exhibition playground is the front door of the exhibition: a SPA with a wizard, the four applications of Fourth Wall Software, and the Director, which plays the scenarios on the stage. This page runs it on one machine, in two ways:

- **Without any backend:** `npm run dev:mock`. The SPA answers itself, from fixtures. It is enough for work on the SPA.
- **With the local platform:** the exhibition's own Aspire host, `src/Platform/Exhibition/Aspire.Host`, beside the platform's. The applications read a real stage, and the Director writes it.

The parts and their contracts are in [The Exhibition Playground](exhibition.md), the catalog in [Scenarios](scenarios.md), the deployment in [the runbook](../Deployment/runbook-exhibition.md), and the local platform in [Running the Platform Locally](../development.md). The design is in [the spec](specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md), section 6.

## What runs where

| Piece | Started by | Address |
| --- | --- | --- |
| The SPA (`exhibition-ui`) | The exhibition's host, or `npm run dev` | `http://localhost:5183` |
| The SPA with the mock | `npm run dev:mock` | `http://localhost:5184` |
| The SPA's preview for the e2e tests | `npm run test:e2e` | `http://localhost:4184` |
| The Director (`director`) | The exhibition's host | `http://localhost:5360` |
| The applications `cad`, `crm`, `hr`, `social` | The exhibition's host | `http://localhost:5361`, `5362`, `5363`, `5364` |
| The dashboard of the exhibition's host | The exhibition's host | `https://localhost:17494` (`http://localhost:15275`) |
| Storyteller API (`api-functions`) | The platform's host | `http://localhost:7071/api` |
| Admin UI (`ui-admin`) | The platform's host | `http://localhost:5173` |

- **The ports are fixed.** The SPA's `.env.development` names them, the services allow only the origin `http://localhost:5183`, and WorkOS staging knows that origin for a sign-in. Open the SPA as `localhost`, not as `127.0.0.1`.
- **Three hosts side by side.** The platform's host has its dashboard on 17294, the Storyteller playground's on 17394, and this one on 17494 (with 21238, 23235 and 22421 behind it; the `http` profile uses 15275 with 19391, 18426 and 20253).

## Without a backend: the mock

```sh
cd src/Platform/Storyteller/sdk.typescript/src && npm run prepare:local   # once, and after a change of the SDK
cd ../../../Exhibition/ui/src && npm run prepare:local
npm run dev:mock                      # http://localhost:5184
npm run dev:mock -- --state=member    # start as a member of the exhibition
```

- **MSW answers in the browser:** the 2S API, the Director and the four applications. Nothing else runs, and no account is needed: a fake visitor signs in.
- **States** are who the visitor is: `signed-out` (the default), `signed-in`, `member` and `closed`. `?mock-state=<name>` in the address picks one for the tab.
- **The admin UI is not mocked.** Its links lead nowhere.
- **The mock's data** are the real answers of the services, written by their tests (see [The mock's fixtures](#the-mocks-fixtures)).
- **Hooks** on `window.exhibitionMock` make what one visitor alone cannot: `startRunAsOther('kaboom')` plays a scenario as another visitor, `setHold(5)` shortens the hold, `appAsleep('crm')` lets an application wake up. [Mock mode](exhibition.md#mock-mode) lists them all.

The [README of the SPA](../../../src/Platform/Exhibition/ui/README.md) has the scripts, the states, the pages and the player, and how to add a backend to the mock.

## With the local platform: the Aspire host

The host starts the Director, the four applications and the SPA against a platform that runs apart from it. Each service is its own machine, as in production: four readers, each restricted to its Solution, and one writer. A restricted reader behaves differently from one that is not, so the local run uses the restricted ones.

### Set it up once

**1. Run the platform.** Start its host, wait for `api-functions` and `ui-admin`, run `db-creator` once for a new database, and sign in once so that your account exists ([Start everything](../development.md#6-start-everything)):

```sh
dotnet run --project src/Platform/Aspire.Host/src
```

**2. Seed the exhibition itself**, the view `default`, and give the API its three `Exhibition` settings, as [The exhibition](../development.md#the-exhibition) says. The wizard's join needs both, and the scenarios link to comparisons of the stage with `default`. The applications and the Director need neither. Without a vault for DbCreator, seed this view with `--public-pairs-only` too, as the stage below.

**3. Register the view `stage` and seed it.** The applications read, and the Director writes, a view of their own. The same data set goes into it:

```powershell
# The container emulator of the platform's host: the value its dashboard shows in the environment of db-creator.
# Leave it out for the Windows emulator (the https-local-cosmos profile), which DbCreator reaches by itself.
$env:ConnectionStrings__cosmos = "<from the dashboard>"

dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed exhibit --view stage --owner user_01… --public-pairs-only --dry-run
dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed exhibit --view stage --owner user_01… --public-pairs-only
```

- **`--owner`** is your account id, the Owner of `fourth-wall` / `toons-and-tyrants`. The seed refuses a project that another account owns.
- **`--public-pairs-only`, locally too.** It leaves out the one `Standard` pair of the set, `globex.lairforce.escrowPin`, so the seed needs no vault, only the database. Nothing of the playground reads that pair: no machine has a secret scope, so the binding `@secret(…)` of LairForce CRM stays as stored either way. And the local stage then holds what the deployed one holds.
- **Without the flag** the seed needs the vault of the API as well, or it refuses the set before it writes anything. Set `AzureKeyVaults__default` to the endpoint of `keyvault` that the dashboard shows in the environment of `db-seed`, as it is (`https://localhost:<port>/`), and `KeyValues__Protection__Emulator` to `true` ([Running it](../Storyteller/data-sets.md#running-it)). A set with a skipped pair is not recorded, so such a later seed adds the pair and finds the rest unchanged.
- **The view** is registered by the seed, with the description of the set, `Production`. For a description of its own, register the view first in the admin UI (`http://localhost:5173/fourth-wall/toons-and-tyrants/views`, **New view**), as the [runbook](../Deployment/runbook-exhibition.md#1-the-view-stage-and-its-seed-s1-s73) does, or with `sform story views create stage --description …`. To start over, delete the view for good (`sform story views delete stage --purge-now --wait -p fourth-wall.toons-and-tyrants`) and seed it again.
- **From the dashboard instead:** the command **Seed with options…** of `db-seed` in the platform's host does the same without a connection string. Check **Data set exhibit** and **Public key/value pairs only**, clear **Data set showcase**, and fill **Owner (--owner)** and **View (--view)**, with `stage`.

The set has 30 annotations, 30 configurations, 11 schemas, 3 templates and 20 pairs, of which the flag skips one. A seed never overwrites a document, so a second run is safe. Check the result:

```sh
sform story config exe.acme.crm.rocket-skates --resolved -p fourth-wall.toons-and-tyrants -v stage   # crm.tickets.prefix is BOOM
```

**4. Make the five machines** with `sform`, signed in to the local API as the Owner of the project ([Start everything](../development.md#6-start-everything) has the sign-in from source):

```powershell
sform account machine create -p fourth-wall.toons-and-tyrants -r -a rst.cad -k ApiKey
sform account machine create -p fourth-wall.toons-and-tyrants -r -a rst.crm -k ApiKey
sform account machine create -p fourth-wall.toons-and-tyrants -r -a rst.hr -k ApiKey
sform account machine create -p fourth-wall.toons-and-tyrants -r -a rst.social -k ApiKey
sform account machine create -p fourth-wall.toons-and-tyrants -w -k ApiKey
```

- **The readers** (`-r`) have `AnnotationRead` and `ConfigurationRead`. `-a rst.{solution}` restricts each to its Solution and what is below it, in every view: the AppUsages, and for `cad` the JobInstance of the gravity suspension worker.
- **The writer** (`-w`) has `AnnotationWrite` and `ConfigurationWrite` on top, and no `-a`: a restricted machine cannot write key/value pairs, and the scenario `west-coast` writes one.
- **Each command prints the machine once**, with its `AccessKey`. That is the API key; it is stored nowhere. `sform account machine -p fourth-wall.toons-and-tyrants` lists the machines, and `sform account machine reset <id>` gives a lost key a successor.

**5. Put the five keys into the user secrets of the host**, from the root of the repository:

```powershell
dotnet user-secrets set "Parameters:cad-api-key" "<AccessKey of the reader of rst.cad>" --project src/Platform/Exhibition/Aspire.Host/src
dotnet user-secrets set "Parameters:crm-api-key" "<AccessKey of the reader of rst.crm>" --project src/Platform/Exhibition/Aspire.Host/src
dotnet user-secrets set "Parameters:hr-api-key" "<AccessKey of the reader of rst.hr>" --project src/Platform/Exhibition/Aspire.Host/src
dotnet user-secrets set "Parameters:social-api-key" "<AccessKey of the reader of rst.social>" --project src/Platform/Exhibition/Aspire.Host/src
dotnet user-secrets set "Parameters:director-api-key" "<AccessKey of the writer>" --project src/Platform/Exhibition/Aspire.Host/src
```

Without a key the dashboard says **Unresolved parameters**: **Enter values** takes it and can save it to the same user secrets. Until then the service of that key waits, and the SPA with it; without the key of the Director the four applications wait too. Aspire keeps a few values of its own in the same store.

### Run it

Start the platform's host first, then, in a second terminal:

```sh
dotnet run --project src/Platform/Exhibition/Aspire.Host/src
```

The console prints the address of the dashboard with its login token; nothing opens a browser. Then open `http://localhost:5183`. `Ctrl+C` in that terminal stops the host and everything it started: the five services, the dev server and the dashboard.

| Resource | What it is |
| --- | --- |
| `director` | The Director on port 5360, in the visitor mode `Open`. Its links **Scenarios** and **Stage** open `GET /api/scenarios` and `GET /api/stage` |
| `cad`, `crm`, `hr`, `social` | The applications on ports 5361 to 5364. They start once the Director answers. **Tenants** opens `GET /api/tenants` |
| `storyteller-director`, `storyteller-cad`, … | The machine of each service, shown under it: the endpoint, the view of the stage and the API key. It runs nothing |
| `exhibition-ui` | The Vite dev server of the SPA on port 5183. It waits for its two steps below and for the five services |
| `exhibition-ui-sdk` | Installs and builds the TypeScript SDK (`node scripts/prepare-local.mjs` in its folder), then finishes |
| `exhibition-ui-installer` | Installs the SPA's packages (`npm run prepare:local`), then finishes |
| **Parameters** | `storyteller-endpoint`, `admin-url` and the five keys, on their own tab |

What the host gives the processes:

```text
all five:      STORYTELLER_ENDPOINT           the parameter storyteller-endpoint
               STORYTELLER_API_KEY            the key of the service's own machine
               Exhibition__Cors__AllowedOrigins__0=http://localhost:5183
applications:  STORYTELLER_KEY=@fourth-wall.toons-and-tyrants.stage.rst.<cad|crm|hr|social>
               Exhibition__Director__Url=http://localhost:5360
Director:      Director__Stage__Organization, __Project, __View
               Director__Visitors__Mode=Open
               Director__Limits__RunsPerVisitorPerHour=1000, __RunsPerScenarioPerDay=1000, __RunsPerDay=1000
SPA:           VITE_API_BASE_URL, VITE_ADMIN_URL, VITE_DIRECTOR_URL, VITE_APP_CAD_URL, VITE_APP_CRM_URL,
               VITE_APP_HR_URL, VITE_APP_SOCIAL_URL
```

- **One credential per process.** The host writes every other `STORYTELLER_*` credential name empty, so a variable that your shell holds for `sform` does not mix with the machine of a service.
- **Settings of the host** are in its `appsettings.json`: `Parameters:storyteller-endpoint` (`http://127.0.0.1:7071/api`), `Parameters:admin-url` (`http://localhost:5173`) and the section `Stage` (`fourth-wall`, `toons-and-tyrants`, `stage`). Change them to run against another stage, or against a deployed API with machines of that deployment.
- **`127.0.0.1`, not `localhost`,** in the endpoint: the Functions host listens on IPv4 only, and a .NET client that connects by the name waits about 2 s for the IPv6 attempt on every new connection.
- **The SPA prepares itself**, as the admin UI does in the platform's host: the SDK step first, then its own packages, each skipping what is up to date. After the platform's host both find everything done. The two hosts share the SDK's folder, so do not start them at the same moment on a clean clone. For a reinstall from scratch, stop `exhibition-ui` and run `npm run prepare:local -- --force` in `src/Platform/Exhibition/ui/src`.
- **The ports are not proxied.** A service that you stop in the dashboard frees its port, so you can run it under a debugger on the same port and the others still find it.
- **A change of a service's code** is not picked up by a restart in the dashboard, which runs the last build. Stop the resource, build the project, start it. The SPA reloads by itself.
- **`npm run dev:mock`** runs beside the host, on its own port.

### Run a service alone

A service reads the same variables from a shell. Stop its resource in the dashboard first, or run it without the host:

```powershell
$env:STORYTELLER_ENDPOINT = "http://127.0.0.1:7071/api"
$env:STORYTELLER_API_KEY = "<the key of the reader of rst.crm>"
$env:STORYTELLER_KEY = "@fourth-wall.toons-and-tyrants.stage.rst.crm"
$env:Exhibition__Cors__AllowedOrigins__0 = "http://localhost:5183"
$env:Exhibition__Director__Url = "http://localhost:5360"

dotnet run --project src/Platform/Exhibition/Apps.Crm/src
```

The Director takes `STORYTELLER_ENDPOINT`, `STORYTELLER_API_KEY`, `Exhibition__Cors__AllowedOrigins__0` and `Director__Visitors__Mode` (`Open`); its stage is `fourth-wall` / `toons-and-tyrants` / `stage` unless `Director__Stage__*` say otherwise. `npm run dev` in `src/Platform/Exhibition/ui/src` starts the SPA on 5183 with the addresses of its `.env.development`, which are the same.

## Visitors: open mode and a real sign-in

- **Open mode.** The host starts the Director with `Director:Visitors:Mode` `Open`: every caller is one and the same visitor, and no token is read. So a run needs no sign-in, anybody can put any run back, and the limits of one visitor count for all. The Director refuses the mode outside the Development environment and on a hosting platform.
- **The limits of runs are out of the way.** With the defaults the tenth run within an hour would close **Start** for that one visitor, and the twentieth run of a scenario would close it for the day. So the host sets `Director:Limits:RunsPerVisitorPerHour`, `RunsPerScenarioPerDay` and `RunsPerDay` to 1000. The 20 seconds between two starts stay.
- **The SPA does not know the mode.** It offers **Start** to a signed-in member only, and sends everybody else to the wizard: a visitor who is signed out to its account step, one who is signed in without the membership to its exhibition step, where the join is. Signed out, start a run with `curl` (below) and watch it in the SPA, as you would watch another visitor's run.
- **Signing in for real on 5183** needs three entries in WorkOS **Staging**, in the application of the admin UI: the redirect URI `http://localhost:5183/callback`, the sign-out URI `http://localhost:5183/` and the CORS origin `http://localhost:5183`. The local API allows every origin. The sign-in is then the one of the local admin UI: the same accounts, and the join of step 2.
- **Without the entries** stay signed out: the applications are open to everyone, and the account step says so when the sign-in is not available. `npm run dev:mock` shows the signed-in pages without a platform.
- **The token check itself** is not exercised by the host. To try it, run the Director alone with `Director__Visitors__Mode=Token` and the `Director:Visitors` settings of [The Exhibition Playground](exhibition.md#settings-of-the-director).

## Play a scenario and watch it

In the SPA, open `http://localhost:5183/scenarios`, pick a scenario and press **Start**. The player shows each write with the status that came back, then the tenants that changed, and counts down the hold. **Put it back** ends the hold early.

By hand, with the Director's API:

```sh
curl http://localhost:5360/api/scenarios             # the catalog; "available": true once the stage is prepared
curl -X POST http://localhost:5360/api/runs -H "Content-Type: application/json" -d '{"scenario":"kaboom"}'   # 201, the run with its id
curl http://localhost:5360/api/stage                 # Busy: the run, each write and its answer
curl http://localhost:5362/api/tenants               # both BoomDesk tenants: "tickets": { "prefix": "KABOOM", … }
curl -X POST http://localhost:5360/api/runs/<id>/restore    # 202: put it back before the hold ends
```

- **The timing.** `kaboom` holds its change for 60 seconds, then the Director restores it. The stage is live while it is `Busy` or `Preparing`, and until 60 seconds after a run or a preparation ended. While it is, an application that somebody asks reads a configuration every 3 seconds and its tenants every 5; otherwise every 30 and 60. A read is due once nine tenths of its interval have passed since the last one started, so a page that polls every 3 seconds gets a read with every poll. So a change shows within a few seconds during a run. The first change of a run from idle can take about 5 seconds more: an application asks the Director whether the stage is live at most once in 5 seconds.
- **One run at a time.** A second start answers `409` `StageBusy`. Two starts need 20 seconds between them.
- **In the admin UI** the stage is the view `stage` of the project: `http://localhost:5173/fourth-wall/toons-and-tyrants/stage/`. Each scenario names its pages, such as `modeling/compare?key=usg.acme.crm&to=default`, the comparison of the stage with `default`.
- **In the dashboard** the console log of `director` has a line per attempt of a write. **Traces** has every request of a service with its calls of the platform under it: a `GET /api/tenants` of an application with its reads, a `PATCH` of the Director. The many `GET /` are the health checks of the host.

## Reset the stage

Restart `director` in the dashboard. Every start of the Director writes the baseline and then restores the whole catalog, so the stage is back at the values of the data set, whatever a run or a crash left. The limits start to count anew, and a scenario that rested after a refused write is available again.

The Director restores only what its catalog names. A value that you changed by hand elsewhere in the stage stays; restore its version in the admin UI. The seed does not help: it never overwrites a document.

## Settings a developer may want

A service takes its settings as environment variables too, and the processes of the host inherit the environment of the shell that starts it. So set them there, before `dotnet run`:

```powershell
$env:Director__Limits__SecondsBetweenStarts = "0"
$env:Exhibition__Refresh__Idle__Configuration = "00:00:05"
dotnet run --project src/Platform/Exhibition/Aspire.Host/src
```

| Setting | Default | Meaning |
| --- | --- | --- |
| `Exhibition:Refresh:Live:Configuration`, `Live:Tenants` | `00:00:03`, `00:00:05` | How often an application reads a configuration and its tenants while the stage is live |
| `Exhibition:Refresh:Idle:Configuration`, `Idle:Tenants` | `00:00:30`, `00:01:00` | The same, otherwise |
| `Exhibition:Refresh:AlwaysLive` | `false` | Always the fast intervals, for an application without a Director |
| `Exhibition:Refresh:WaitBudget` | `00:00:02` | How long a request waits for a read in flight when the application holds an earlier answer; then it answers from that one |
| `Director:Limits:SecondsBetweenStarts` | `20` | Between any two starts; `0` turns it off |
| `Director:Limits:RunsPerVisitorPerHour` | `10`; the host sets `1000` | In open mode everybody is that one visitor |
| `Director:Limits:RunsPerScenarioPerDay`, `RunsPerDay` | `20`, `100`; the host sets `1000` for both | Per day of UTC; a reached one closes **Start** until the next day or the next start of the Director |
| `Exhibition:RateLimit:ReadsPerMinute`, `ActionsPerMinute` | `600`, `30` | Per client address and service; a script that plays many actions meets the second one |

- **An interval or the wait budget is a `TimeSpan`** between one second and one hour. `3` is three days, and stops the application at its start.
- **The settings of the host win.** What the host sets itself (the list above, the three limits of runs among them) cannot be changed from the shell. To try a limit, run the Director alone ([Run a service alone](#run-a-service-alone)).
- **Everything else**, the visitor settings and the fixed timings of the Director among them, is in [The Exhibition Playground](exhibition.md#settings-of-the-director).

## Tests

No test needs the host, a platform, Docker or a secret. The .NET tests open loopback ports only.

```sh
dotnet test --project src/Platform/Exhibition/Shared/test
dotnet test --project src/Platform/Exhibition/Apps.Shared/test
dotnet test --project src/Platform/Exhibition/Apps.Cad/test
dotnet test --project src/Platform/Exhibition/Apps.Crm/test
dotnet test --project src/Platform/Exhibition/Apps.Hr/test
dotnet test --project src/Platform/Exhibition/Apps.Social/test
dotnet test --project src/Platform/Exhibition/Director/test
```

```sh
cd src/Platform/Exhibition/ui/src
npm run lint
npm run typecheck
npm test            # Vitest
npm run test:e2e    # Playwright on the mock, desktop and mobile, with axe; port 4184
```

- **Stop the host first**, or the service in its dashboard: a running service holds its build output, and the build of its tests fails with "being used by another process".
- **The applications' and the Director's tests** run against a fake Storyteller API over the files of the data set `exhibit`, and play every scenario of the catalog.
- **The Aspire host has no tests.** `dotnet build src/Platform/Exhibition/Aspire.Host/src/Aspire.Host.Exhibition.csproj` checks that it compiles; a run is its test.
- **Node 26** prints a warning about `localStorage` in Vitest; `NODE_OPTIONS=--no-experimental-webstorage npm test` runs without it.

## The mock's fixtures

The files in `src/Platform/Exhibition/ui/src/app/mock/fixtures/` are the real answers of the services at the baseline, with the clock fixed:

| File | Is | Written by |
| --- | --- | --- |
| `scenarios.json`, `stage.json` | `GET /api/scenarios` of the Director, and a stage with a finished run | `MockFixtureTests` of `Director/test` |
| `{app}.tenants.json`, `{app}.app.json` | `GET /api/tenants` and `GET /api/app` of an application | `CatalogTests` of `Apps.Cad/test`, `Apps.Crm/test`, `Apps.Hr/test` and `Apps.Social/test` |

The tests compare each file with what the code answers now, and fail when one differs. Never edit a fixture by hand. After a change of an answer on purpose, let the tests write the files:

```sh
EXHIBITION_WRITE_FIXTURES=1 dotnet test --project src/Platform/Exhibition/Director/test --filter-class "*MockFixtureTests"
EXHIBITION_WRITE_FIXTURES=1 dotnet test --project src/Platform/Exhibition/Apps.Crm/test --filter-class "*CatalogTests"   # and Apps.Cad, Apps.Hr, Apps.Social
```

In PowerShell set `$env:EXHIBITION_WRITE_FIXTURES = "1"` first, and remove it afterwards. Then build again, because a test compares the copy in its output folder, run the tests without the variable, run the SPA's tests, which read the same files, and commit the files after a look at their diff.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `exhibition-ui` stays in `Waiting` | A service that it waits for has not started. A missing key shows as **Unresolved parameters** at the top of the dashboard; a service that stopped at its start says why in its console log |
| An application answers `503` `PlatformUnavailable` with "This application is not connected to the platform yet." | It has no endpoint or no `STORYTELLER_KEY`. Its start log names the variable. Under the host this does not happen; it does when you run a service alone |
| An application answers `503` `PlatformUnavailable` with "The platform did not answer. The application keeps asking." | The platform is down, or `storyteller-endpoint` points elsewhere. Start the platform's host; the application asks again with the first request after its interval |
| The first call of an application takes about ten seconds | The same: the client tries four times before it gives up, about 2 s each against a port that refuses. The calls after it answer at once until the next read is due. In the SPA the page says that the application is waking up. An application that has read the platform before does not wait that long: a request waits 2 seconds at most for a read in flight (`Exhibition:Refresh:WaitBudget`; `GET /api/tenants` twice that), then answers from its last list and snapshots, which a failed read marks stale |
| An application answers `503` with "The platform did not let the application read. Its machine is missing or may not read here." | The platform answered `401` or `403`. Its console log has the code: `403 AnnotationRestricted` is a reader with the wrong restriction, such as the key of `rst.crm` given to `hr`; `401` is a key that the platform does not know, such as one of another database. Check the five user secrets against the machines |
| An application answers `503` with "The platform does not have what the application asked for." | The platform answered `404` for the Solution: the view `stage` is not seeded, or the `Stage` section of the host names another view or project |
| `GET /api/stage` stays `Preparing`, and a start answers `409` `StageBusy` "The stage is still being set." | The Director cannot reach the platform for its first restore. It tries again every 15 seconds; start the platform's host |
| Every scenario has `"available": false` with "The platform turned a write of this scenario down. It rests until the Director starts again." | The Director's restores got `404`: the view `stage` is not seeded. Its console log has the line, as `… answered 404 NotFound`. Seed the view, then restart `director` |
| A start answers `503` `PlatformUnavailable` with "The Director has no key to the platform, so nothing can be played." | The Director has no endpoint or no credential. Under the host this does not happen; it does when you run it alone without `STORYTELLER_ENDPOINT` or `STORYTELLER_API_KEY` |
| A start answers `503` with "The platform no longer lets the Director write, so nothing can be played." | The platform answered `401` or `403` to the writer: a wrong key, a machine without the write scopes, or one made with `-a`. Fix the key and restart `director` |
| A start answers `429` `TooSoon` | Two starts need 20 seconds between them, also under the host. Wait `retryAfterSeconds`, or start the host with `Director__Limits__SecondsBetweenStarts` `0` in its shell |
| A start answers `429` `VisitorLimit`, `ScenarioLimit` or `DailyLimit` | Not under the host, which sets these three limits to 1000. It happens when you run the Director alone in open mode, where everybody is one visitor: the eleventh run within an hour is refused. Set `Director__Limits__RunsPerVisitorPerHour` and the other two in its shell, or restart it |
| The seed of `exhibit` stops with exit `2` before it writes anything | The set has one `Standard` pair, and no vault is configured for DbCreator. Seed with `--public-pairs-only`, the view `default` too: `seed exhibit --owner user_01… --public-pairs-only`, then the same with `--view stage`. Each seed then creates 19 of the 20 pairs |
| `sform account machine create` ends with `44` `StepUpRequired` | The API is not a Debug build, or has `Auth:StepUp:Enabled` set: it asks for a sign-in of the last 10 minutes. Sign in again and repeat the command. A Debug build of the API leaves the step-up off |
| The log of `crm` warns about a binding that stays as text | Expected. Two values of the set stay bindings for the machines of the playground: `application.apiKeyReference` of BoomDesk and `crm.ransom.escrowPin` of LairForce CRM. The application reads such a value as nothing. One line per changed read, not per poll |
| **Start** in the SPA leads to the wizard | The SPA starts runs for a signed-in member only. Signed out, Start leads to the account step: add the WorkOS staging entries, or start the run with `curl`. Signed in without the membership, it leads to the exhibition step: join there, and the wizard returns to the scenario |
| The account step says "Sign-in is not available right now" | The SPA cannot reach the API of `storyteller-endpoint`. The applications and the scenarios work without it |
| A request from the SPA fails with a CORS error | The page is not `http://localhost:5183`. The services allow that origin only |
| `exhibition-ui-sdk` or `exhibition-ui-installer` fails, and `exhibition-ui` keeps waiting | The console log of the step says why. Node 22.18 or newer must be on `PATH`. By hand, the same two steps are `npm run prepare:local` in the SDK's folder and then in the SPA's |
| A build fails with "being used by another process" | The host runs the service that the build writes. Stop the resource, or the host |
| A service stops at its start with "address already in use" | Something else listens on its port: a second copy of the host, or the same service that you started alone. The ports are those of [What runs where](#what-runs-where) |
