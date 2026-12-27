# Show the API Error Message for a Concurrent-Change 409 on sform Schema Writes

## Overview

A lost concurrency race on a schema write now carries the code `Conflict` from the API. Its output in `sform` is pinned on every layer, for `set`, the save of `edit`, `delete` and `restore`. `sform story schema annotation set rst.invoicing --import x.json` that loses the race prints the two lines below and exits with `2`:

```text
! Failed to change the schema for rst.invoicing in project '…' and view '…' after multiple retries (3) due to concurrent modifications.
Error code: Conflict
```

The output and the exit code came from 424-215, which already sent every schema write error through `KeyValueConsoleExtensions.WriteApiError`. That work had no test of the race on the annotation and descendant layers or on the save of `edit`. This change adds those tests, adds the code in the API, and updates the documentation. This review covers [Show the API Error Message for a Concurrent-Change 409 on sform Schema Writes](../2026-12-06%20Show%20the%20API%20Error%20Message%20for%20a%20Concurrent-Change%20409%20on%20sform%20Schema%20Writes.md) in full, in one phase. Linear: [424-76](https://linear.app/424fun/issue/424-76/show-the-api-error-message-for-a-concurrent-change-409-on-sform-schema).

The review of the pull request changed parts of sections 1, 2, 3 and 5 afterwards: the race is mapped in one place, for templates too, its message names the schema, and `edit` keeps an edit that it could not save. Sections 1 to 6 describe the first round; [Review of the pull request](#review-of-the-pull-request) describes what changed and what holds now.

## What Was Done

### 1. sform: no change of the source

As specified. `src/Platform/Cli/src` does not change. The exit code of a lost race stays `2`, as 424-215 made it for every `4xx`. There is no dedicated retryable code.

### 2. API: `ErrorCode` `Conflict` on the schema `PUT`s and `DELETE`s

As specified, in `src/Platform/Storyteller/Api.Functions/src/V1/ConfigurationSchemaHttp.cs`:

- A new private helper, `ToConflictResult(SchemaConcurrencyException)`, sits next to `ToConflictResult(SchemaValidationException)`. It returns `409` with an `ErrorResponse` that has the message of the exception and `ErrorCode = ErrorCodes.Conflict`.
- The six catches of `SetConfigurationSchema`, `DeleteConfigurationSchema`, `SetAnnotationSchema`, `DeleteAnnotationSchema`, `SetDescendantTypeSchema` and `DeleteDescendantTypeSchema` return it.
- The restore in `ConfigurationSchemaHttp.Restore.cs` uses it too, so its answer does not change. All seven answers are now built in one place.
- No using was needed: `ErrorCodes` is in the parent namespace `_42.Platform.Storyteller`.

The OpenAPI descriptions, the body types and both SDKs are unchanged. The NSwag client reads the code into `SchemaValidationErrorResponse.ErrorCode` for the `PUT`s and into `ErrorResponse.ErrorCode` for the `DELETE`s. The admin UI, the TypeScript SDK and the MCP server need no change.

### 3. Tests

**sform**, in `src/Platform/Cli/test/Commands/SchemaOperationsTests.cs`. The exceptions are built as the SDK throws them: the `409` of a `PUT` or a restore is an `ApiException<SchemaValidationErrorResponse>`, and that of a `DELETE` an `ApiException<ErrorResponse>`. Each exception's message is the OpenAPI description of its route. Each test expects the exact lines of the output, so the description cannot appear. The tests of a race also check for it by name.

| Test | Layers | Expected |
| --- | --- | --- |
| `Set_ConcurrentChange_PrintsTheServerMessageAndTheCode` | all three | `! <message>`, `Error code: Conflict`, `2` |
| `Set_ConcurrentChangeWithoutACode_PrintsTheServerMessage` | all three | `! <message>`, `2` (an API before this change) |
| `Edit_ConcurrentChangeOnSave_PrintsTheServerMessageAndTheCode` | all three | the same two lines, `2`; the calls `get`, `edit`, `put` in this order; the save sends the edited document |
| `Set_FailedComplianceCheck_ListsTheConfigurations` (was a fact of the type layer) | all three | the message, `annotationKey (view)`, `  <message>`, `2` |
| `Edit_FailedComplianceCheckOnSave_ListsTheConfigurations` | all three | the same lines, `2` |
| `Delete_ConcurrentChange_PrintsTheMessageAndTheCode` (was `Delete_ConcurrentChange_PrintsTheMessage`, type only, without a code) | all three | the two lines, `2` |
| `Restore_ConcurrentChange_PrintsTheMessageAndTheCode` | all three | the two lines, `2` |

The test of the race on `set` replaces `Set_ConcurrentChange_PrintsTheServerMessage`. That test covered the type layer without a code. The issue calls it `Set_ConcurrentChange_PrintsTheTextOfTheException`, its name before 424-215. The helpers changed with the tests:

- `SetupGet` returns its setup, as `SetupSet` does, so a test can add a callback. The existing callers add `.ReturnsAsync(StoredSchema())`.
- `SetupEditor` takes an optional callback.
- `SetupDelete` is new.
- `ShouldNotDumpTheException` takes the description to look for, and checks for any `Status: ` line.

The class has 71 tests. Before, it had 53.

**API**, in `src/Platform/Storyteller/Api.Functions/test/ConfigurationSchemaHttpTests.cs`: `WriteOrDelete_LostToConcurrentChanges_IsAConflictWithItsCode` is one theory over the six handlers. The schema service throws `SchemaConcurrencyException` through `VersionRestoreHttpTests.ThrowingProxy`. Each answer is a `ConflictObjectResult` with an `ErrorResponse` whose code is `Conflict` and whose message is the exception's. The test was checked by mutation. Without the code in the helper, the six cases and `VersionRestoreHttpTests.Schema_ViolationsAndConcurrentChanges_AreConflicts` fail.

All unit tests of `Api.Functions` (4291) and of the CLI (2596) pass.

### 4. Documentation

- `docs/Platform/Storyteller/definitions.md`:
  - The HTTP bullet of the race now reads "`409` with `ErrorCode` `Conflict`", on a `PUT`, a `DELETE` or a restore. It also says that a generated client reads both `409` bodies of a `PUT` into `SchemaValidationErrorResponse`, and that the code or the missing entries tell the race apart.
  - The section on concurrency of the versions says "`409` with `ErrorCode` `Conflict`, and the request can be repeated". It now agrees with the restore's "As a write: … `Conflict`".
  - The CLI section has its own bullet for the race. The race prints the server's message and `Error code: Conflict` and exits with `2`. Nothing was stored, a new run of `edit` opens the current document, and `--force` does not get past a lost race.

  **Deviation:** the spec asked to rename the race in place in the `4xx` bullet and add one sentence. A separate bullet reads better. The `4xx` bullet no longer names the race.
- `docs/Platform/Storyteller/annotation-lifecycle.md`: the row `Conflict` of the error codes now names a schema write or delete.

### 5. Out of scope

All as specified and not changed:

- the same gap in the template `PUT`, `PATCH` and `DELETE` (`TemplateHttp.cs`, lines 156, 234 and 285);
- the OpenAPI descriptions and a regeneration of the SDKs;
- a retryable exit code;
- a retry in `sform`.

### 6. Phases and commits

As planned:

1. `docs`: the spec.
2. `test(platform)`: the `sform` tests.
3. `fix(platform)`: the code `Conflict` in the API with its test and the documentation.
4. `docs`: this review.

One more `test(platform)` commit came from the review below.

### Code review

A review workflow ran three reviewers: correctness of the code, quality of the tests, and accuracy of the documentation. A skeptic checked each finding. The code reviewer found nothing.

**Refuted, but acted on:**

- The test of a race on `restore` threw the type layer's OpenAPI description on all three layers. The annotation and descendant-type restores of the SDK have a longer text. The skeptic refuted it as a defect: the output never shows the description, and the exact lines and the dump check still fail on a regression. The test now throws the text of each layer anyway, as the SDK does.

**Refuted:**

- "The review is missing." It is this file, the last phase of the plan.

### Review of the pull request

On 2026-12-27 the branch was rebased on `main` (no conflicts), and the findings of the Grok review of pull request #248 were checked against the code. CodeRabbit had no findings.

**Fixed:**

- **A lost race was not logged, and every handler caught it by itself.** The seven catches of the schema handlers and the four of `TemplateHttp` returned the `409` themselves, so `ExceptionHandlingMiddleware` never wrote its warning `Request rejected with …`, and the service does not log either. `ErrorResponseMapping.TryMap` now maps `SchemaConcurrencyException` and `TemplateConcurrencyException` to `409` and `Conflict`. The eleven catches and the helper of section 2 are gone, and the middleware answers and logs. This also gives the `PUT`, `PATCH` and `DELETE` of a template the code, which section 5 had left out. The body does not change: the serializer of the worker leaves nulls out (`Backend.CosmosDb/src/EntryPoint.cs`), as the one of MVC does, so the generated clients, which refuse a `null` member, still read it.
- **The message showed the id of the Cosmos DB item, and said "update" for a delete.** It was `Failed to update schema 'default.cfs.t.exe' …`. The service now passes the same description as its `VersionNotFound` message (`exe`, `rst.payments`, `exe under rst.payments`), and the message says "Failed to change the schema for …". The property `SchemaId` of the exception, which nothing read, is `Subject`. The message of a template says "Failed to change the template for exe …". An import of a view shows the same messages in its items.
- **A failed save of `edit` lost the edited document.** `EditorService` deletes its file before the save, and the documentation of this change told the user to run `edit` again. `SchemaOperations.EditAsync` now writes the edited document to a new file and prints its path with the `set` command that saves it, as `sform story edit` and `sform project settings edit` do. The command names the project and the view, and repeats `-f`. A `401` or a network error keeps the edit too, and is still reported by the top level.

**Tests:** `LostRace` in `Api.Functions/test` runs a handler through the real middleware, and checks the status, the code, the message and the one warning in the log. It covers the six writes and deletes, the three restores, and the five writes of a template. `SchemaOperationsTests` checks the kept file and the exact line for each failed save, with `--force`, after a `401` and a network error, when the file cannot be written, and that a successful save keeps no file. `CosmosSchemaRestoreTests` checks the message of the service for a write, a delete and a restore.

**Not changed:**

- `edit` still sends no version, so a change that another user saved while the editor was open is overwritten without a `409`. The schema routes have no `If-Match`. It is a change of the API contract for an issue of its own; `definitions.md` now says that the last save wins.
- The compliance `409` has no code. A client tells it by its entries (`Errors`), and a new code is a contract change.
- `ConfigurationSchemaHttpTests` uses the proxy of `VersionRestoreHttpTests`. The tests of this project share their doubles this way (`MachineRestrictionHttpTests.RecordingProxy`, `ExceptionHandlingMiddlewareTests.BindingsFeature`).
- `ShouldNotDumpTheException` refuses any line with `Status: `. No message of the server has it, and the tests compare the exact lines anyway.
- The finding on the names of the two `ToConflictResult` overloads: only one is left.

### Left for later

- An `If-Match` on the schema writes, and its use by `edit`.
- `sform story config edit` and `sform story template edit` lose an edit whose save fails in the same way.
- The next regeneration of the SDKs can add "(ErrorCode Conflict)" to the descriptions of the `409`s of the schema and template writes, as the restore's description has.
