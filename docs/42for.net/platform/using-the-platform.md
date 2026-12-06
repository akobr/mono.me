# Using the platform

Storyteller is the actor you talk to. It stores the annotation catalog and the configuration that hangs from it. A supervisor and a scheduler beside it are still ideas; the [overview](overview) describes them, and the [road map](road-map) says what exists and what comes next. Everything on this page is the catalog itself: how it is addressed, how you write it, and how a running service reads it.

## Organization, project, view

| Scope | Meaning | Conventional name |
| --- | --- | --- |
| Organization | Who owns the catalog | `house` |
| Project | One product inside that organization | `main` |
| View | One edition of that product's catalog and configuration | `default` |

A full key puts the three scopes in front of the annotation key:

```text
@house.main.default.exe.northwind.invoicing.production
```

Use a second view (`preview`, `2026-q4`) when you want a parallel configuration you can diff and then promote. The annotation keys stay the same, so a service can be pointed at a view without a new model.

A view comes into existence with its first write; nothing has to be created first. To give views a description and list them cheaply, register them: `GET /v1/{org}/{project}/views` lists the registered views and `default`, `POST` registers one, and `PUT .../views/{view}` sets its description. Administrators can add `?discover=true` to also find views that hold data but are not registered. A project has a description too: `GET /v1/access/projects` lists your projects with your role and their descriptions, and an Administrator sets one with `PUT /v1/access/points/{org}.{project}`.

New organization, project, and view names use 2 to 63 lower-case letters, digits, or hyphens, start with a letter or a digit, and contain no dots, because the dot separates the parts of a key. A few words that the API and the admin UI use in their addresses are reserved, for example `access`, `views`, and `members`. The API checks the organization and project in every address too, and a view for dots: an address that names something else, such as `/v1/Acme/app/...` or `/v1/acme.app/x/...`, answers `400` with `InvalidName`.

## What a service reads

At runtime a satellite already knows which subject, responsibility, and context it is serving. It asks for the execution:

```text
GET /v1/house/main/default/configuration/exe.northwind.invoicing.production
```

The body is the effective configuration: ancestors merged, `@` expressions still visible. That is the document to log, to diff, and to show in a support tool.

```text
GET /v1/house/main/default/configuration/exe.northwind.invoicing.production/resolved
```

The body is the same document with expressions evaluated. Secret sources are included only for a caller with secret rights: a user with a project role of `ContributorWithSecrets` or higher, or a machine with the scope `Secrets.Read`. By default, every machine with that scope gets the secrets, whether it signs in with an API key or as a federated machine. An Administrator can limit them to federated machines, to machines with a certificate, or to both ([which machines get secrets](/cli/github-action#secrets-need-more-than-a-credential)). Any other machine with `Secrets.Read` then gets the header `X-2S-Secrets-Withheld` instead of the secrets: `federation-required` when only federated machines get them, `mtls-required` when machines with a certificate do. A person who calls through an assistant's actor, such as the MCP server, has secret reads withheld by default and gets `X-2S-Secrets-Withheld: actor-restricted`. Where the platform requires a recent sign-in (by default under AuthKit, not under Entra ID or Keycloak), a person whose role allows secret reads but whose sign-in is older than the platform's window, 10 minutes by default, gets `X-2S-Secrets-Withheld: step-up-required`: signing in again brings the secrets back, and machines never meet it. An assistant's actor wins: through it the header stays `actor-restricted`. Everyone else receives the document with those secret expressions left unresolved.

```text
GET /v1/house/main/default/configuration/exe.northwind.invoicing.production/resolved?format=env
```

A service that reads flat keys or another file format instead of the nested document asks for a format. The body is then the configuration's `Content` alone, without the envelope: `flat` is a JSON object of `IConfiguration` keys (`db:host`), `properties` is a Spring Boot `.properties` file (`db.host`), `env` a `.env` file (`DB__HOST`) and `yaml` YAML for Helm values or Spring. The effective and the resolved read both take `?format=`; without it, or with `json`, they answer the configuration model. A document that the format cannot represent, for example with two names that differ only in case, answers `422` with `ErrorCode` `format.<rule>` and the JSON path of the problem, never a value. The [formats' documentation](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/configuration-formats.md) lists the rules of each format.

```text
GET /v1/house/main/default/configuration/exe.northwind.invoicing.production/composition
```

The body explains the effective configuration: every document merged into it (ancestor configurations and type templates) with its content, the merges in order, and the merge that set each value. It is for people and support tools, not for a service at runtime, and it needs access to the whole project: a machine restricted to its key gets `403 AnnotationRestricted`.

The effective and resolved reads return an `ETag`, and so does the composition. A service that polls sends it back in `If-None-Match`, and gets `304 Not Modified` without a body while nothing has changed. Each format has its own `ETag`, so a tag answers 304 only for the format it was read in. A document without bindings (no `@` expressions and no object bindings) is answered cheaply. A document whose bindings read key/value pairs or annotation values is answered cheaply too: the platform remembers which versions of them the last evaluation read, and checks only those versions. JSON-e templates, and Key Vault secrets for a service that receives secrets, are evaluated on every poll, so their 304 saves only the transfer.

A .NET service does not have to write that loop. The package `42.Platform.Storyteller.Configuration` reads the execution's configuration into `IConfiguration` with `builder.Configuration.AddStoryteller()`, polls it with `If-None-Match`, keeps the last good document when the platform is unreachable, and, with `42.Platform.Storyteller.Configuration.KeyVault`, resolves Key Vault references with the service's own identity. Its settings come from `STORYTELLER_*` environment variables: its credential variables and `STORYTELLER_ENDPOINT` are the ones `sform` reads and `sform account machine create` prints, and it also needs `STORYTELLER_KEY`, the execution's full key; the [provider's documentation](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/configuration-provider.md) lists them.

Two packages sit next to it. `42.Platform.Storyteller.Hosting` tells a service who it is: the annotation of its key with its subject, responsibility, usage and context, and whether its subscription is in effect. It also serves a worker that holds a responsibility for every customer: the worker learns which subjects use the responsibility in a context, who was added, changed or removed, and keeps the resolved document of each of them in memory, with options bound per subject. `42.Platform.Storyteller.Aspire.Hosting` passes the `STORYTELLER_*` variables from an Aspire AppHost to the projects, executables and containers it starts. Their documentation: [Hosting for .NET](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/hosting.md) and [Aspire Hosting Integration](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/aspire.md). The [developer guide](documentation/) introduces every package in a few minutes, starting with the [configuration provider](documentation/configuration).

The service does not merge customer files, environment files, and default files itself. The execution key is the merge.

Give each execution its own machine, restricted to its key (`sform account machine create -a exe.northwind.invoicing.production`, or the annotation key on **New machine** in the admin UI). Such a machine gets `Annotation.Read` and `Configuration.Read`, so it reads that execution, its units of execution and their configuration. With `-w` it also gets `Annotation.Write` and `Configuration.Write`, and writes them one at a time too. A service that needs the secrets of its configuration adds `--scope secrets-read` to `-r` or `-w`. Deleting them, restoring them or creating many at once also needs the management scope `Annotation.Manage` (`-m annotation-manage`), which a service rarely needs. It reaches nothing else in the project: other annotations, lists, templates, and key values answer `403 AnnotationRestricted`. Only the list of views and the binding catalog stay readable, because they hold no annotation data. The ancestors still reach it through the effective configuration. Give a machine that only reads no write scope. A worker that serves every customer of a module gets a machine restricted to the responsibility instead (`-a rst.invoicing`): it reads the responsibility's usages and executions, and their configuration.

## What a person browses

The catalog is queryable by type. These reads are how you answer the operational questions the model was built for.

| You want | Read |
| --- | --- |
| Every subject, responsibility, usage, context, and execution | `GET /v1/{org}/{project}/{view}/annotations` |
| Subjects, optionally filtered by name | `GET /v1/{org}/{project}/{view}/subjects` |
| Responsibilities | `GET /v1/{org}/{project}/{view}/responsibilities` |
| Usages of a responsibility or a subject | `GET /v1/{org}/{project}/{view}/usages` |
| Contexts | `GET /v1/{org}/{project}/{view}/contexts` |
| Executions | `GET /v1/{org}/{project}/{view}/executions` |
| Units and units of execution | `GET /v1/{org}/{project}/{view}/units` and `.../units-of-execution` |
| One record | `GET /v1/{org}/{project}/{view}/annotations/{key}` |
| What hangs under a record | `GET /v1/{org}/{project}/{view}/annotations/{key}/{descendants}` |

`descendants` is one of `usages`, `contexts`, `executions`, `units`, `units-of-execution`, or `all`. A responsibility has no contexts. A unit's only descendants are units of execution.

A continuation token pages large catalogs. Name filters on the collection routes find a customer or a module without scanning the whole graph by eye: `nameQuery`, `responsibilityNameQuery`, `subjectNameQuery`, `contextNameQuery` or `unitNameQuery`, depending on the route, takes an exact name (`northwind`), a contained text (`%north%`) or a regular expression that starts with `^` or ends with `$` (`^north`, `-eu$`). Exact and contained names compare case-sensitively, and so does a pattern unless it turns on `(?i)` (`^(?i)north`). An invalid pattern answers `400`. The filters run on each page of up to 1000 annotations, so a filtered page can hold fewer items, or none, and still carry a continuation token: follow it until it is absent. [Annotation lifecycle](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/annotation-lifecycle.md) lists the parameters of each route.

## Writing the catalog

Send an annotation to:

```text
POST /v1/{org}/{project}/{view}/annotations/{key}
```

`PUT` on the same path does the same. The body replaces what you can edit: a field it does not hold is cleared.

To change single fields, send a `PATCH` to the same path instead. Its body is a JSON Merge Patch (`application/merge-patch+json`), where a field left out keeps its value and `null` clears it, or a JSON Patch (`application/json-patch+json`), as for configuration:

```text
PATCH /v1/{org}/{project}/{view}/annotations/{key}
Content-Type: application/merge-patch+json

{ "Title": "Invoicing (EU)", "Values": { "plan": "pro" } }
```

The platform merges the patch into the stored record, so a change another client made to another field at the same time is kept. `Values` merge name by name, and a label you add is kept once. A `PATCH` never creates a record: a missing or deleted key answers `404`.

A read of one record answers its version in the `ETag` header, and so do `POST` and `PATCH` (`PUT` does not). Send it back in `If-Match` to write only that version: when someone changed the record in between, the write answers `412` and changes nothing, so read it again. `If-None-Match: *` on a `POST` only creates, and answers `412` when the key exists.

A batch is `POST /v1/{org}/{project}/{view}/annotations`.

You can also post a list of compact lines to `POST /v1/{org}/{project}/{view}/annotations/simple`. A line that already starts with a type code is that key. A line without a code is read by its length:

| Line | Becomes |
| --- | --- |
| `northwind` | Subject `sbt.northwind` |
| `northwind.invoicing` | Usage `usg.northwind.invoicing` |
| `northwind.invoicing.production` | Execution `exe.northwind.invoicing.production` |
| `northwind.invoicing.production.nightly-export` | Unit of execution |
| `rst.invoicing` | Responsibility |
| `cnt.northwind.production` | Context |
| `unt.invoicing.nightly-export` | Unit, with type `event` until you set a real trigger |

The records are stored in the project and view of the route, like every other write.

Creating an execution creates the missing subject, context, responsibility, and usage, and records the names on the parents. Creating a unit of execution does the same, including the unit and the execution. After that, set titles and configuration on the parents you care about.

Deleting a subject removes its contexts and the usages and executions that belong to it. Deleting a responsibility removes that capability's records: the responsibility, its units, and the usages and executions of that capability. The subject itself stays, so the customer remains in the catalog after a module is retired.

A delete is reversible for 90 days. The deleted records, with their configuration, leave every read and wait under `.../annotations/deleted`:

| You want | Call |
| --- | --- |
| What was deleted, newest first | `GET /v1/{org}/{project}/{view}/annotations/deleted` |
| Which of these keys are deleted | `POST .../annotations/deleted/lookup` with `{ "Keys": [...] }` |
| Bring records back, with what was deleted with them | `POST .../annotations/deleted/restore` with `{ "Keys": [...] }` |
| Remove a deleted record now (Administrator) | `DELETE .../annotations/deleted/{key}` |
| Who changed a record, and what | `GET .../annotations/{key}/history` |

Writing a key that is deleted creates it again with the new content and an empty configuration. To keep the old configuration, restore the key first and then `PATCH` it, so the restored record keeps what you do not change.

## Writing configuration

```text
PUT /v1/{org}/{project}/{view}/configuration/{key}
```

The body is the JSON object to merge into the stored document. `PATCH` on the same path applies a JSON Patch to the stored document. `DELETE` clears it.

All configurations of a view, without their documents, one page of up to 1000 at a time:

```text
GET /v1/{org}/{project}/{view}/configurations?annotationType=exe&keyPrefix=exe.northwind&continuationToken=…
```

Each entry carries the annotation key and type, the version, the author, the last change, the hash of the effective document, and whether the annotation has a document of its own.

Versions of that stored document:

```text
GET /v1/{org}/{project}/{view}/configuration/{key}/versions
GET /v1/{org}/{project}/{view}/configuration/{key}/versions/{version}
GET /v1/{org}/{project}/{view}/configuration/{key}/versions/{version}/diff
GET /v1/{org}/{project}/{view}/configuration/{key}/versions/{version}/diff/{versionFrom}
```

To go back to an earlier version, restore it:

```text
POST /v1/{org}/{project}/{view}/configuration/{key}/versions/{version}/restore
```

The document of that version is stored again, as it was, as the newest version, also after `DELETE` cleared it. The new version names the one it came from (`RestoredFrom`), and the annotation's history records the restore. Restoring the current version, or a version with the current document, changes nothing and says so (`Outcome` `Unchanged`). A version that fails the schema is rejected with `409` unless you add `?force=true`. For a deleted annotation it answers `409 AnnotationDeleted`: restore the annotation first. A version that expired or never existed answers `404 VersionNotFound`.

A diff between views compares the effective configuration:

```text
GET /v1/{org}/{project}/{view}/configuration/{key}/diff/{viewTo}
```

The response is a structured diff, or a unified diff when you ask for that format. Use it before pointing a service at the new view.

## Writing schemas

Schemas belong to a view, like configuration: each view has its own schemas, with their own versions. A second view can try a schema change while `default` keeps its schemas.

| Layer | Path |
| --- | --- |
| Every annotation of a type | `PUT /v1/{org}/{project}/{view}/configuration-schema/type/{annotationType}` |
| One annotation | `PUT /v1/{org}/{project}/{view}/configuration-schema/{key}` |
| Descendants of one annotation | `PUT /v1/{org}/{project}/{view}/configuration-schema/{key}/type/{annotationType}` |
| The merged schema a write will be checked against | `GET /v1/{org}/{project}/{view}/configuration-schema/{key}/definition` |

`annotationType` is the short code: `rst`, `sbt`, `cnt`, `usg`, `exe`, `unt`, `uxe`. The body is a JSON Schema. A write of configuration that fails the combined schema is rejected, and the error names the key.

Each layer keeps its versions under `…/versions` of its path, as configuration does, and `POST …/versions/{version}/restore` brings one back as the newest version. When stored configurations do not comply with it, the restore is rejected with `409`, unless you add `?force=true`. Templates do the same under `/v1/{org}/{project}/{view}/template/{annotationType}/versions/{version}/restore`.

## Exporting and importing a view

A view can be exported as one zip and imported into any view of any project: its annotations, schemas, templates and configurations, or some of these kinds. [Configuration](configuration#export-and-import) explains what an archive holds. Both run as jobs: the start answers `202` with the job, and you read the job until its `Status` is `Succeeded` or `Failed`.

| You want | Call |
| --- | --- |
| Start an export | `POST /v1/{org}/{project}/{view}/exports` with `{ "Format": "Git", "Include": ["Annotations", "Templates"] }` |
| Its state, then the zip | `GET .../exports/{id}`, then `GET .../exports/{id}/archive` |
| Start an import | `POST .../imports?include=annotations,templates&existing=skip&dryRun=true` with the zip as the body |
| Its result | `GET .../imports/{id}` |

- `Format` is `Folder` (the default) or `Git`.
- `Include`, and the comma-separated `include` of an import, name the kinds: `Annotations`, `Schemas`, `Templates` and `Configurations`. Without them, all four are included.
- `existing` is `Overwrite` (the default) or `Skip`. `force=true` stores schemas and configurations that break each other, with a warning. `dryRun=true` reports every outcome without writing anything.
- The result of an import counts the documents per kind and in total, and lists every document that was not unchanged, with its kind, outcome, error code and warnings.
- Exporting and importing, and reading their jobs, need the `Administrator` role on the project, or `Owner`; below it, the API answers `403`. For a user, the role alone decides. A machine has no role. It needs the management scope `Configuration.Transfer`, which an Administrator gives it on purpose, and the scopes of each included kind: to export, `Annotation.Read` for annotations and `Configuration.Read` for the other three; to import, what writing the kind directly needs: `Annotation.Write` and `Annotation.Manage` for annotations, `Configuration.Write` and `Schema.Write` for schemas, `Configuration.Write` and `Template.Write` for templates, `Configuration.Write` for configurations. So its scopes decide the kinds: a machine that may only write configurations imports with `include=configurations`. A machine restricted to an annotation gets `403 AnnotationRestricted`, whatever its scopes, because a transfer spans the whole view (see [What a service reads](#what-a-service-reads)). An unrestricted machine without one of the scopes it needs gets `403 AccessDenied`, with a message that names the scope.

`sform` starts the job, waits for it, and saves or prints the result:

```text
sform story export -f git -x                          # the view as a checked-out repository
sform story import ./my-view --existing skip --dry-run
```

## A minimal session

The following is the whole loop for one customer of one module. Paths assume the organization `house`, the project `main`, and the view `default`.

Create the running instance. Parents appear with it.

```json
["rst.invoicing", "exe.northwind.invoicing.production"]
```

Post that array to `.../annotations/simple`.

Set the product default and the customer override.

```text
PUT .../configuration/rst.invoicing
{ "currency": "EUR", "retries": 3, "features": ["vat"] }

PUT .../configuration/sbt.northwind
{ "currency": "NOK", "residency": "norway" }

PUT .../configuration/usg.northwind.invoicing
{ "plan": "enterprise", "features": ["e-invoice"] }
```

Require a plan on every usage of invoicing.

```text
PUT .../configuration-schema/rst.invoicing/type/usg
{
  "type": "object",
  "required": ["plan"],
  "properties": {
    "plan": { "type": "string" }
  }
}
```

Read the document the production service should use.

```text
GET .../configuration/exe.northwind.invoicing.production/resolved
```

From here the work is repetition of the same loop: a new context for a sandbox, a unit for the nightly export, a second view when the next change should be reviewed as a diff. The [examples](examples/) are that loop filled in for products with very different nouns.
