# Scenarios

A scenario is one small change on the stage of the [exhibition playground](exhibition.md), and what the applications make of it. The Director applies the change through the API as a machine, holds it for a while, and puts it back. A scenario is data: a JSON file that names each write with both values, what to apply and what to restore. So the Director remembers nothing, and the restore of the whole catalog brings the stage back to the data set `exhibit`.

The files are in `src/Platform/Exhibition/Director/src/Scenarios/`, with [a README](../../../src/Platform/Exhibition/Director/src/Scenarios/README.md) for whoever edits them. The design is section 4.1 of [the spec](specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md).

- [The catalog](#the-catalog)
- [The files](#the-files)
- [A scenario](#a-scenario)
- [A step and its write](#a-step-and-its-write)
- [Effects](#effects)
- [Admin links](#admin-links)
- [The baseline and the order](#the-baseline-and-the-order)
- [What the Director checks at its start](#what-the-director-checks-at-its-start)
- [Writing a new scenario](#writing-a-new-scenario)
- [What a scenario must never do](#what-a-scenario-must-never-do)

## The catalog

Ten scenarios, in the order of `_order.json`. The first one is the one that the wizard of the SPA plays.

| `id` | What is written, in the view `stage` | Level | What a visitor sees | Hold |
| --- | --- | --- | --- | --- |
| `kaboom` | Configuration of `usg.acme.crm`: `/crm/tickets/prefix` `BOOM` → `KABOOM` | Application | Both BoomDesk tenants number their tickets `KABOOM-…`; LairForce CRM keeps its own prefix | 60 s |
| `slow-skates` | Annotation `cnt.acme.rocket-skates`: the value `topSpeedKmh` 1200 → 900 | Department | Tickets of Rocket Skates drop from `critical` to `high`: a rule of the AppUsage reads the value through a binding | 60 s |
| `contract-over` | Annotation `exe.acme.crm.rocket-skates`: `IsDisabled` true | AppUsage | The tenant is `Disabled`, and BoomDesk refuses to work for Rocket Skates | 45 s |
| `hang-time` | Configuration of `cnt.acme.anvil-logistics`: `/physics/gravityDelayMs` 3000 → 8000 | Department | The anvil hangs for eight seconds before the worker lets go: the JobInstance reads the value with `@config` | 90 s |
| `gravity-on` | Configuration of `usg.acme.cad`: `/cad/simulation/gravity` 0 → 9.81 | Application | Parts fall instead of drifting off | 60 s |
| `nine-lives` | Configuration of `usg.acme.hr`: `/hr/survivalTracking/livesPerEmployee` 9 → 10, which the schema refuses, then 9 → 3 | Application | The platform refuses ten; then three hearts in every ToonDayHR Department | 60 s |
| `more-leave` | Configuration of `rst.hr`: `/hr/leave/baseDays` 20 → 25 | Solution | `leave.totalDays` grows by five in all four HR tenants: 27, 30, 22 and 35 become 32, 35, 27 and 40 | 45 s |
| `west-coast` | Pair `globex.takeover.target`: `East Coast` → `West Coast` | KeyValue | The countdown of both ScorpioSlack channels reads "West Coast takeover" | 45 s |
| `gif-freeze` | Configuration of `exe.globex.social.doomsday-ux`: `/appUsage/teamBuilding/gifQuotaPerDay` 10 → 0 | AppUsage | No GIFs in `#doomsday-device-ux`; the other channel keeps its 50 | 60 s |
| `rebrand-acme` | Annotation `sbt.acme`: the value `brandColor` `#E8412C` → `#0E8A7D` | Company | The six Acme tenants of CAD, CRM and HR turn teal; Globex stays purple | 60 s |

Every `restore` value is the value of the data set `exhibit`. A test reads the set's files and fails when one differs.

## The files

| File | Content |
| --- | --- |
| `{id}.json` | One scenario; the file name is its `id` |
| `_baseline.json` | Writes that are applied only, before the catalog is restored |
| `_order.json` | The ids of the scenarios in the order that the SPA shows them |
| `README.md` | The notes for an author; not embedded |

The Director embeds every `*.json` of the folder in its assembly, so the published service has no `Scenarios` folder. Each file is valid JSON with 2 spaces, UTF-8 without a BOM, and a newline at its end.

## A scenario

```json
{
  "id": "kaboom",
  "title": "Rename the tickets",
  "teaser": "BOOM is fine. KABOOM is better.",
  "story": "BoomDesk numbers its tickets with the prefix that its Application sets. …",
  "level": "Application",
  "summary": "One value on the Application; both Departments inherit it.",
  "holdSeconds": 60,
  "steps": [
    {
      "id": "prefix",
      "title": "Change the prefix on the Application",
      "explain": "One JSON Patch on the configuration of usg.acme.crm: it replaces /crm/tickets/prefix. …",
      "outcome": "Accepted",
      "write": {
        "kind": "ConfigurationPatch",
        "key": "usg.acme.crm",
        "apply": [{ "op": "replace", "path": "/crm/tickets/prefix", "value": "KABOOM" }],
        "restore": [{ "op": "replace", "path": "/crm/tickets/prefix", "value": "BOOM" }]
      },
      "effects": [
        {
          "app": "crm",
          "tenants": ["exe.acme.crm.rocket-skates", "exe.acme.crm.tunnel-painting"],
          "baseline": { "tickets.prefix": "BOOM", "tickets.numberFormat": "BOOM-000000" },
          "expect": { "tickets.prefix": "KABOOM", "tickets.numberFormat": "KABOOM-000000" },
          "unchanged": ["exe.globex.crm.talent-acquisition"],
          "note": "Create a ticket in either Department: its number starts with KABOOM. LairForce CRM keeps its own prefix."
        }
      ]
    }
  ],
  "admin": [
    { "label": "Compare the stage with default", "path": "modeling/compare?key=usg.acme.crm&to=default" },
    { "label": "How the configuration of BoomDesk is composed", "path": "configurations/usg.acme.crm/effective?show=composition" }
  ]
}
```

| Member | Meaning |
| --- | --- |
| `id` | The file name without `.json`, in kebab-case. It is a segment of the SPA's route, `/scenarios/{id}` |
| `title`, `teaser` | A few words each; the teaser is the joke |
| `story` | Two to four sentences: what the visitor is about to see, and which idea of the platform it shows |
| `level` | The type of what the scenario writes, in the project's names: `Solution` (`rst`), `Company` (`sbt`), `Application` (`usg`), `Department` (`cnt`), `AppUsage` (`exe`), `Job` (`unt`), `JobInstance` (`uxe`), or `KeyValue` for a pair |
| `summary` | One sentence: what kind of change it is and how far it reaches |
| `holdSeconds` | How long the change stays before the Director puts it back, from 1 to 120. The catalog holds 60, less when a glance is enough (45), and more when the visitor has to act and wait (90 for `hang-time`) |
| `steps` | The writes, in order; at least one |
| `admin` | Pages of the admin UI that show the change |

A step:

| Member | Meaning |
| --- | --- |
| `id` | The id of the step, unique in its scenario |
| `title` | A few words |
| `explain` | What the call does, in the platform's terms: the kind of the write, the key, the path or the value, and how the change reaches the tenants |
| `outcome` | `Accepted` or `Refused`: what the platform must answer |
| `write` | The write: `kind`, `key`, `apply` and, for an `Accepted` step, `restore` |
| `effects` | What the applications must show; `[]` for a step without an effect |

The Director answers the catalog as `GET /api/scenarios`, with each write as the exact call: the method, the path below the API's base, the content type and the body ([The Director](exhibition.md#the-endpoints-of-the-director)). The SPA reads the effects; the Director does not.

## A step and its write

| `kind` | `key` | Call | `apply` and `restore` |
| --- | --- | --- | --- |
| `ConfigurationPatch` | The annotation key | `PATCH v1/{organization}/{project}/{view}/configuration/{key}`, `application/json-patch+json` | JSON Patch arrays (RFC 6902) of `replace` operations, with the same paths in both. Each path exists in that annotation's **own** stored document (`configurations/{key}.conf.json` of the set), not only in its effective one |
| `AnnotationPatch` | The annotation key | `PATCH v1/{organization}/{project}/{view}/annotations/{key}`, `application/merge-patch+json` | Merge patches of `Values`, `IsDisabled` or `ExpiresAt`, with the same members in both. An explicit `null` clears `ExpiresAt` |
| `KeyValueSet` | The key of a public pair | `PUT v1/{organization}/{project}/{view}/key-values/{key}`, `application/json` | `{ "Value", "ContentType" }`, with the content type of the pair in `key-values.json` in both. The platform compares the content type too: a write without it would be a changing write |

- **A `restore` value is the stored value**, in the same JSON type: `0` is not `0.0`, and `20` is not `"20"`. A value of an annotation is restored to the one in `annotations/{key}.json`.
- **`IsDisabled` is restored with `false`.** The set's annotation has no such member, and the platform takes a missing `IsDisabled` for `false`, so that restore changes nothing on a fresh stage.
- **A `Refused` step** is a write that the platform must answer with `409`, as a schema does. It has no `restore` member, because it stores nothing, and its effects are `[]`. A run fails when the platform takes the write (`StepNotRefused`). During a run its record shows the platform's sentence and the first error of the schema: `… #/hr.survivalTracking.livesPerEmployee: NumberTooBig`.
- **What a `Refused` step writes is covered by another step.** An `Accepted` step of the same scenario writes the same kind, key and paths, so its `restore` puts the value back when a view without its schemas takes the write after all.
- **Writes that change nothing write nothing.** A restore on a clean stage makes no version, so the Director restores freely.

## Effects

An effect says what an application must show: `app` (`cad`, `crm`, `hr` or `social`), the `tenants` it applies to, and the values at paths of a tenant's `settings` before (`baseline`) and after (`expect`), with the same paths in both.

- **Paths** are the paths of `settings` in the [tables of the applications](exhibition.md#the-four-applications), such as `tickets.prefix` or `leave.totalDays`, and the reserved path `status` (`Active`, `Disabled`, `Scheduled`, `Expired`). They are not paths of the configuration.
- **Tenants whose values differ get an effect each.** Tenants with the same values share one: `more-leave` has four effects, `kaboom` one.
- **Every watched path that changes is in the effect.** A computed value counts: `tickets.numberFormat` follows `tickets.prefix`, and `leave.totalDays` follows `leave.baseDays`.
- **`unchanged`** lists tenants of the same application that stay as they are and are worth showing next to the changed ones. It may be empty or missing. A tenant is never in both lists.
- **`note`** says what to look at, or what to do, in the application.
- **Values** are JSON strings or numbers as the application answers them: `0`, `9.81`, `27`, `"#E8412C"`.

## Admin links

`path` is relative to `{adminUrl}/{organization}/{project}/{view}/`, without a leading slash; the view is the stage. The catalog uses what fits the write:

| Write | Path |
| --- | --- |
| `ConfigurationPatch` | `modeling/compare?key={key}&to=default`, the comparison of views of the written key, and `configurations/{key}/effective?show=composition`, its composition |
| `AnnotationPatch` | `annotations/{key}`, and `modeling/compare/selection?kind=annotations&to=default&key={key}`, the comparison of the selection |
| `KeyValueSet` | `key-values/{key}` |

One more page may show where the change is read: the configuration that holds the binding (`configurations/{key}`), a resolved configuration (`configurations/{key}/resolved`) or a schema (`modeling/schemas/annotation/{key}`). No path leads to a list of versions, which is not paged. The paths assume that the other view is named `default`.

## The baseline and the order

**`_baseline.json`** holds writes that are applied only, before the catalog is restored:

```json
{
  "writes": [
    { "kind": "AnnotationPatch", "key": "exe.acme.crm.rocket-skates", "apply": { "ExpiresAt": null }, "explain": "…" },
    { "kind": "AnnotationPatch", "key": "exe.globex.social.doomsday-ux", "apply": { "ExpiresAt": null }, "explain": "…" }
  ]
}
```

- **It clears `ExpiresAt`** of the two AppUsages that expire in the data set, on 2027-04-01 and 2027-12-21. So the two tenants stay `Active` in the stage, and their scenarios do not end with the dates of the set.
- **A write of the baseline has no `restore`.** The Director sends the baseline at every start; after the first time it changes nothing.
- **The stage is the set plus the baseline.** A `baseline` value of an effect is a value of the stage, not of the set.

**`_order.json`** is an array of the ids, in the order that `GET /api/scenarios` answers and the SPA shows. Embedded files come in alphabetical order, and the wizard plays the first scenario of the catalog, which is `kaboom` by this file.

## What the Director checks at its start

The Director reads the catalog when it starts (`ScenarioCatalog.Load`, `Director/src/Catalog/`) and stops with the file and the rule when something is wrong, for example `The catalog of scenarios is not valid. kaboom.json: holdSeconds: must be a whole number from 1 to 120.`

| Where | Rule |
| --- | --- |
| The folder | `_baseline.json` and `_order.json` exist. Every other file is `{id}.json`: no other name starts with an underscore. No file is there twice |
| `_order.json` | An array of ids. It lists every scenario once, and no id without a file |
| Any object | It has only the members that the Director knows, and no member twice. A typo such as `restor` stops the service. Every text is a text that is not empty |
| A scenario | `id` is the file name, in kebab-case. `level` is one of the eight. `holdSeconds` is a whole number from 1 to 120. `steps` has at least one step, with ids of their own. `admin` is an array |
| A step | `outcome` is `Accepted` or `Refused`. An `Accepted` step has a `restore` that writes the same as its `apply`; a `Refused` step has none. `effects` is an array |
| A write | `kind` is one of the three. `key` has only letters, digits, dots, hyphens and underscores |
| A `ConfigurationPatch` | At least one operation, each `{ "op": "replace", "path", "value" }`. `path` is a JSON pointer to a member, such as `/crm/tickets/prefix`. No path twice |
| An `AnnotationPatch` | Only `Values`, `IsDisabled` and `ExpiresAt`, and at least one of them. `Values` names at least one value. `IsDisabled` is true or false. `ExpiresAt` is a text or null |
| A `KeyValueSet` | Only `Value`, a text, and `ContentType` |
| An effect | `app` is `cad`, `crm`, `hr` or `social`. `tenants` names at least one key. `baseline` names at least one path, and `expect` has the same paths. A key of `unchanged` is no tenant of the effect |
| An admin link | `path` has no leading slash, no `://`, no backslash and no `.` or `..` segment, and no segment `versions` |
| A `Refused` step | Another step of the scenario, an `Accepted` one, writes the same kind, key and paths |
| The baseline | `{ "writes": [ … ] }`. A write has `kind`, `key`, `apply` and `explain`, and no `restore` |

The Director does not check a value against the data set, a path against the applications, or a tenant against the stage. The tests do.

## Writing a new scenario

1. **Pick the change, and read the files of the set** (`src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/`), never your memory. A `ConfigurationPatch` replaces a member of the annotation's own document, so the path must be in `configurations/{key}.conf.json`. A pair must be a public one of `key-values.json`.
2. **Read the schemas** of the set (`schemas/`): the type schema, the schema of the annotation, and the descendant-type schema of its parent. An `Accepted` value has to pass them, a `Refused` one has to fail.
3. **Write `{id}.json`**, with the members in the order of the example. The `restore` value is the stored value, in its JSON type.
4. **Derive the effects** from the files:
   - Merge the documents in the order of [inheritance](../Storyteller/inheritance.md). For an AppUsage: the Application (Solution, Company, the `usg` template, its own), then the Department (Company again, the `cnt` template, its own), then the `exe` template and its own document. A JobInstance merges its Job first, then its AppUsage.
   - Mind the Company, which reaches an AppUsage twice: a scalar that an Application sets over its Company is set back by the Department's copy of the Company.
   - Resolve the bindings on the merged document of the tenant ([binding](../Storyteller/binding.md)). A pair is read whenever the configuration is resolved.
   - Map the document to `settings` by the [tables of the application](exhibition.md#the-four-applications). The `job.` paths of `cad` come from the JobInstance's document.
   - Take the baseline from the stage, not from the set: `_baseline.json` has cleared the two expiry dates.
5. **Pick the admin links** by the table above, and check each path against the admin UI's routes (`src/Platform/ui.admin/src/app/typed-router.d.ts`).
6. **Add the id to `_order.json`.**
7. **Tell the tests about it.** A settings path that no scenario used before needs its document path in `Director/test/Support/StageReader.cs`. Four tests name the scenarios on purpose and fail until they follow: `CatalogTests` of `Director/test` (the ten in their order), `TestSupportTests` of `Apps.Shared/test`, `CatalogTests` of the application that the effect names (the scenarios of that application), and `test/unit/api/fixtures.test.ts` of the SPA.
8. **Run the tests** (below), then let them rewrite the fixtures of the SPA's mock.

A scenario needs no code while its effects name settings that the applications have. A new setting is a change of the application (`ReadSettings`), of its table in [exhibition.md](exhibition.md#the-four-applications) and of its fixture.

### The tests that play it

```sh
dotnet test --project src/Platform/Exhibition/Director/test
dotnet test --project src/Platform/Exhibition/Apps.Crm/test    # the application that the effect names
```

| Test | What it checks |
| --- | --- |
| `CatalogTests` (`Director/test`) | The rules of the table above, each with a catalog that breaks it |
| `CatalogAgainstDataTests` (`Director/test`) | Against the files of the set, which are linked into the output of the tests: every target exists, a `replace` path exists in the stored document, every `restore` is the stored value, an `apply` changes the value, the value of a `Refused` step breaks the schema of the set, the baseline clears every expiry of a tenant, and every tenant of an effect is an AppUsage of the effect's application that is `Active` two years from now |
| `RunTests` (`Director/test`) | Every scenario is played once by the real Director against a fake API over the stage in memory: every `baseline` value is seen before the run, every `expect` value while it is applied, the tenants listed as unchanged do not change, and the restore leaves the stage exactly as it was |
| `CatalogTests` of an application | For every scenario with an effect on it, the running application shows the baseline values, then the expected ones after the write, then the baseline again after the restore, and the tenants listed as unchanged stay as they were |

- **The stage in memory** (`Apps.Shared/test/Stage/`) loads the files of the set and runs the platform's own merge, patch and binding code over them. A write of a scenario changes it as the platform would, and a write that changes nothing reports so.
- **It has no schemas.** The fake API of the Director checks a patch of `usg.acme.hr` against the set's own schema file, so `nine-lives` is refused there. An application's check skips a `Refused` step. Only a real platform proves a refusal by another schema.
- **The application's check** goes through the real application: the write goes to the stage, the clock moves past the idle interval, and the test reads `GET /api/tenants`.

### The fixtures of the SPA's mock

`scenarios.json` in `src/Platform/Exhibition/ui/src/app/mock/fixtures/` is the Director's real answer of `GET /api/scenarios`. After a change of the catalog, `MockFixtureTests` fails until the file is rewritten:

```sh
EXHIBITION_WRITE_FIXTURES=1 dotnet test --project src/Platform/Exhibition/Director/test --filter-class "*MockFixtureTests"
dotnet build src/Platform/Exhibition/Director/test    # a test compares the copy in its output folder
dotnet test --project src/Platform/Exhibition/Director/test
```

Then run the SPA's unit tests (`npm test` in `src/Platform/Exhibition/ui/src`), which parse the file with the SPA's Zod schemas, and commit the file after a look at its diff. The mock plays the new scenario from the fixture: a run sets the `expect` values of its effects on the mock tenants. The fixtures of the applications (`{app}.tenants.json`) change only when an application's answer at the baseline changes. [Local development](local-development.md#the-mocks-fixtures) has the same for every fixture.

### The texts

The voice of the exhibition: short, dry, playful, true. American spelling, no exclamation marks, no marketing words. Say "the exhibition", "the stage", "the admin UI", "Fourth Wall Software", "Acme Corp", "Globex", and the project's type names: Company, Department, Solution, Application, AppUsage, Job, JobInstance. A joke has to be true in the data set.

## What a scenario must never do

- **Anything that needs a delete.** A scenario replaces a value that the data set has, and puts it back. It creates and deletes nothing: an annotation, a configuration, a pair or a version. A create or a delete of an annotation needs a scope that the Director's machine does not have, and a delete cannot be restored by a write that carries the old value.
- **Add or remove a member.** A `ConfigurationPatch` has only `replace` operations, so the restore is a replace too. An `add` or a `remove` stops the Director at its start.
- **Write a view other than the stage.** A write has no view: it goes to `Director:Stage:View`. The view `default` stays what its seed holds, and the Director refuses to start with it outside Development.
- **Touch a secret.** A `KeyValueSet` writes a public pair. The machine has no secret scope, and a scenario's values are shown to everybody: in the catalog, in the SPA and in the versions of the stage.
- **Write a schema or a template.** There is no kind for them, and the machine has no scope for them.
- **Carry a value of a visitor.** A visitor chooses a scenario id and nothing else. Every value that is written is in the file.
- **Lean on a date.** A tenant of an effect stays `Active` two years from now, by the set or by the baseline. A test fails otherwise.
- **Link to a list of versions.** It is not paged, and the stage has many versions.
