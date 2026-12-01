# The scenario catalog

The scenarios of the exhibition playground, as data. The Director embeds every `*.json` of this folder, validates the catalog at its start and plays one scenario at a time on the stage (the view `stage` of the exhibition). The design is in section 4.1 of [the spec](../../../../../../docs/Platform/Exhibition/specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md).

| File | Content |
| --- | --- |
| `{id}.json` | One scenario; the file name is its `id` |
| `_baseline.json` | Writes that are applied only, once, before the catalog is restored: they clear `ExpiresAt` of the two AppUsages that expire in the data set |
| `_order.json` | The ids of the scenarios in the order the SPA shows them; the first one is what the wizard plays. A scenario that the list does not name stops the Director at its start |
| `README.md` | This file; not embedded |

A scenario carries both values of every write: what to apply and what to restore. So the Director remembers nothing, and the restore of the whole catalog brings the stage back to the data set `exhibit` (`src/Platform/Storyteller/DbCreator/src/data-sets/exhibit`). Every `restore` value is therefore the value of that set, and a test of the Director fails when one differs.

## A scenario

```json
{
  "id": "kaboom",
  "title": "Rename the tickets",
  "teaser": "BOOM is fine. KABOOM is better.",
  "story": "…",
  "level": "Application",
  "summary": "One value on the Application; both Departments inherit it.",
  "holdSeconds": 60,
  "steps": [
    {
      "id": "prefix",
      "title": "Change the prefix on the Application",
      "explain": "…",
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
          "note": "…"
        }
      ]
    }
  ],
  "admin": [{ "label": "Compare the stage with default", "path": "modeling/compare?key=usg.acme.crm&to=default" }]
}
```

| Member | Rule |
| --- | --- |
| `id` | Kebab-case, the file name |
| `title`, `teaser` | A few words each; the teaser is the joke |
| `story` | Two to four sentences: what the visitor is about to see, and which idea of the platform it shows |
| `level` | The type of what the scenario writes, in the project's names: `Solution` (`rst`), `Company` (`sbt`), `Application` (`usg`), `Department` (`cnt`), `AppUsage` (`exe`), `Job` (`unt`), `JobInstance` (`uxe`), or `KeyValue` for a pair |
| `summary` | One sentence: what kind of change it is and how far it reaches |
| `holdSeconds` | How long the change stays before the Director puts it back: 60, less when a glance is enough, more when the visitor has to act and wait; at most 120 |
| `steps` | The writes, in order |
| `admin` | Pages of the admin UI that show the change |

## A step and its write

`outcome` is `Accepted` or `Refused`. A `Refused` step is a write that the platform must answer with `409` (a schema): it has no `restore` member and no effects (`[]`), and its `explain` says which rule refuses it and that the platform answers `409`. End a scenario with an `Accepted` step, so there is something to see.

| `kind` | `key` | `apply` and `restore` |
| --- | --- | --- |
| `ConfigurationPatch` | The annotation key | JSON Patch arrays of `replace` operations, with the same paths in both. Each path exists in that annotation's **own** stored document (`configurations/{key}.conf.json`), not only in its effective one. The `restore` value is the stored value, in the same JSON type: `0` is not `0.0`, `20` is not `"20"` |
| `AnnotationPatch` | The annotation key | Merge patches of `Values`, `IsDisabled` or `ExpiresAt`, with the same members in both. A value is restored to the one in `annotations/{key}.json`. `IsDisabled` is restored with `false`: the platform takes a missing `IsDisabled` for `false`, so that restore changes nothing in a fresh stage |
| `KeyValueSet` | The key of a public pair | `{ "Value", "ContentType" }`, with the content type of the pair in `key-values.json` in both |

Before you pick a value, read the schemas of the set (`schemas/`): the type schema, the schema of the annotation, and the descendant-type schema of its parent (`usg.globex.social.exe.schema.json` checks every AppUsage of ScorpioSlack). An `Accepted` value has to pass them, a `Refused` one has to fail.

`explain` says exactly what the call does, in the platform's terms: the kind of the write, the key, the path or the value, and how the change reaches the tenants.

## Effects

An effect says what an application must show: `app` (`cad`, `crm`, `hr` or `social`), the `tenants` it applies to (AppUsage keys of that application), and the values at paths of the tenant's `settings` before (`baseline`) and after (`expect`), with the same paths in both.

- **Paths** are the paths of `settings` in the spec's tables (sections 3.1 and 3.3 to 3.6), such as `tickets.prefix` or `leave.totalDays`, and the reserved path `status` (`Active`, `Disabled`, `Scheduled`, `Expired`). They are not paths of the configuration.
- **Tenants whose values differ get an effect each.** Tenants with the same values share one.
- **Every watched path that changes is in the effect.** A computed value counts: `tickets.numberFormat` follows `tickets.prefix`, `leave.totalDays` follows `leave.baseDays`.
- **`unchanged`** lists tenants of the same application that stay as they are and are worth showing next to the changed ones. It may be empty.
- **`note`** says what to look at, or what to do, in the application.

Derive every value from the files of the set, never from memory:

1. Merge the documents in the order of [inheritance.md](../../../../../../docs/Platform/Storyteller/inheritance.md): for an AppUsage the Application (Solution, Company, the `usg` template, its own), then the Department (Company again, the `cnt` template, its own), then the `exe` template and its own document. A JobInstance merges its Job first, then its AppUsage. Scalars are replaced, objects merged, arrays unioned.
2. Mind the Company, which reaches an AppUsage twice: a scalar that an Application sets over its Company is set back by the Department's copy of the Company.
3. Resolve the bindings on the merged document of the tenant ([binding.md](../../../../../../docs/Platform/Storyteller/binding.md)): a binding that a Solution or a Company stores is evaluated on the document being read, so `@config` reads the tenant's merged document, `@annotation` with a type reads the values of the tenant's ancestor of that type, and a pair is read whenever the configuration is resolved. The `job.` paths of `cad` come from the JobInstance's document, resolved the same way.
4. Take the baseline from the stage, not from the set: `_baseline.json` has cleared the two expiry dates.

## Admin links

`path` is relative to `{adminUrl}/{organization}/{project}/{view}/`, without a leading slash; the view is the stage. Use what fits the write:

| Write | Path |
| --- | --- |
| `ConfigurationPatch` | `modeling/compare?key={key}&to=default`, the comparison of views of the written key, and `configurations/{key}/effective?show=composition`, its composition |
| `AnnotationPatch` | `annotations/{key}`, and `modeling/compare/selection?kind=annotations&to=default&key={key}`, the comparison of the selection |
| `KeyValueSet` | `key-values/{key}` |

One more page may show where the change is read: the configuration that holds the binding (`configurations/{key}`), a resolved configuration (`configurations/{key}/resolved`) or a schema (`modeling/schemas/annotation/{key}`). Never link to a list of versions (`…/versions`): it is not paged.

Every path of the catalog was checked against the admin UI's routes: the pages under `src/Platform/ui.admin/src/app/pages/[org]/[project]/[view]/` and their patterns in `src/Platform/ui.admin/src/app/typed-router.d.ts`. The query parameters are the ones the pages read: `key` and `to` (`modeling/compare.vue`), `kind`, `to` and `key` (`modeling/compare.selection.vue` through `parseCompareQuery` of `utils/view-compare.ts`), and `show=composition` (`components/configuration/ConfigurationEffective.vue`). Check a new path the same way.

## Texts

The voice of the exhibition: short, dry, playful, true. American spelling, no exclamation marks, no marketing words. Say "the exhibition", "the stage", "the admin UI", "Fourth Wall Software", "Acme Corp", "Globex", and the project's type names: Company, Department, Solution, Application, AppUsage, Job, JobInstance. A joke has to be true in the data set.

## The files

Valid JSON, 2 spaces, UTF-8 without BOM, a newline at the end. Members in the order of the example above.

## The checks

The Director reads the catalog when it starts and stops with the file and the rule when something is wrong (`ScenarioCatalog.Load`): a member it does not know, an `id` that is not the file name, a `level` or a `kind` outside its list, `holdSeconds` outside 1 to 120, a `restore` that does not write the same paths as its `apply`, a `Refused` step with a `restore`, an effect whose `expect` has other paths than its `baseline`, an admin path that leaves the view or lists versions, a scenario that `_order.json` does not name. One rule goes beyond the shape: what a `Refused` step writes must be covered by the `restore` of another step of the same scenario (same kind, key and paths), so the scenario is put back whole when a view without its schemas takes the write after all.

The tests of the Director (`src/Platform/Exhibition/Director/test`) check the rest against the data set and by playing: `CatalogAgainstDataTests` (every target exists, every `restore` is the stored value, every tenant stays Active), and `RunTests` (every scenario is played once against the stage in memory, with every `baseline` and `expect` value seen). A new settings path needs its document path in `test/Support/StageReader.cs`. Run them with `dotnet test --project src/Platform/Exhibition/Director/test`.
