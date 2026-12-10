# Show the API Error Message for a Concurrent-Change 409 on sform Schema Writes

Linear: [424-76 Show the API error message for a concurrent-change 409 on sform schema writes](https://linear.app/424fun/issue/424-76/show-the-api-error-message-for-a-concurrent-change-409-on-sform-schema)

The sequel of [Show the API Error Message for a 400 on sform Schema Writes](2026-10-19%20Show%20the%20API%20Error%20Message%20for%20a%20400%20on%20sform%20Schema%20Writes.md) (424-69). Its "Out of scope" left this `409` as a follow-up.

## Problem

`sform story schema type|annotation|descendant set|edit` can lose a concurrency race. Another writer changes the schema at the same time, and the server's three retries run out. When the issue was written, `sform` printed `Error occurred:` with the OpenAPI description of the `409`, "Existing configurations are not compliant with the provided schema. A concurrent modification is returned as ErrorResponse.". So it looked like a failed compliance check. Then came `Status: 409` and an empty response. The exit code was `1`, a crash.

The output itself has since been fixed. [sform Defects Found by the CLI Test Cases](reviews/2026-11-08%20sform%20Defects%20Found%20by%20the%20CLI%20Test%20Cases.md) (424-215) sent every write error of the schema commands through one helper. That helper prints the server's message and code. It also gave every rejected request (`4xx`) the exit code `2`. Two parts of the issue are still open:

1. **The acceptance is not pinned.** `SchemaOperationsTests` has one concurrent-change case: `set` of a type schema. Nothing covers `set` of an annotation or descendant-type schema, or the save of `edit` on any layer. The compliance output is pinned only for `set` of a type schema. A regression in the shared path for one layer or one command would go unnoticed.
2. **The server gives the race no code.** The schema `PUT`s and `DELETE`s answer a lost race with an `ErrorResponse` that has a message and no `ErrorCode`. The schema restore, the configuration writes and the other conflicts of the API send `ErrorCode` `Conflict`. A client can tell the two `409`s of a schema `PUT` apart only by the empty `Errors` list. `sform` prints the message without an `Error code:` line, unlike the same race on `restore`, `config set` or `template restore`. The documentation contradicts itself here (see Current State).

## Current State

All paths are relative to `src/Platform/` unless they start with `docs/`.

### sform

- `Cli/src/Commands/Schemas/SchemaOperations.cs`: `SetAsync` (line 55), the save of `EditAsync` (line 127) and `DeleteAsync` (line 140) catch every `ApiException` except a `401`. They call the private `WriteApiError` (line 358), which only calls `SchemaValidationConsole.WriteWriteError`.
- `Cli/src/Output/SchemaValidationConsole.cs`, `WriteWriteError` (line 13): `TryWrite` first. It takes an `ApiException<SchemaValidationErrorResponse>` with entries in `Errors`, a failed compliance check. It prints the message, then `annotationKey (viewName)` and the messages of each entry, and returns `2`. Any other exception goes to `KeyValueConsoleExtensions.WriteApiError`.
- `Cli/src/Output/KeyValueConsoleExtensions.cs`, `WriteApiError` (line 244), prints the server's message with `WriteImportant` (`! …`). When there is a code, it prints `Error code: <code>` on the next line. `ReadError` (line 304) reads the message and code of an `ApiException<ErrorResponse>`, and of an `ApiException<SchemaValidationErrorResponse>`. Its comment names the concurrent change. `ExitCodeOf` (line 292) maps a `409` to `2`.
- The restore goes through `VersionRestoreConsole.RestoreVersionAsync` and the same `WriteWriteError`.

So a concurrent change on `set` or on the save of `edit` prints `! <message>` and exits with `2` today. It does not dump the exception.

### The SDK

`Storyteller/Sdk.NSwag/src/ApiSdk.g.cs` reads the `409` of `SetConfigurationSchemaAsync`, `SetAnnotationSchemaAsync`, `SetDescendantTypeSchemaAsync` and `RestoreSchemaVersionAsync` as `SchemaValidationErrorResponse`. That type has `Errors`, `Message`, `Hint`, `ErrorCode`, `Details` and `Error`. It reads the `409` of the three `Delete*SchemaAsync` as `ErrorResponse`. Both bodies already have an `ErrorCode`.

### The server

`Storyteller/Api.Functions/src/V1/ConfigurationSchemaHttp.cs` catches `SchemaConcurrencyException` in six handlers. Each returns `new ConflictObjectResult(new ErrorResponse(ex.Message))` without a code:

| Handler | Catch (line) |
| --- | --- |
| `SetConfigurationSchema` | 139 |
| `DeleteConfigurationSchema` | 180 |
| `SetAnnotationSchema` | 290 |
| `DeleteAnnotationSchema` | 331 |
| `SetDescendantTypeSchema` | 457 |
| `DeleteDescendantTypeSchema` | 505 |

Precedents that send the code:

- `ConfigurationSchemaHttp.Restore.cs` (line 172) catches the same exception and returns the same body with `ErrorCode = ErrorCodes.Conflict`.
- The configuration `PUT`, `PATCH` and `DELETE` get `ConflictException(…, ErrorCodes.Conflict)` from `CosmosConfigurationService`. `ErrorResponseMapping` answers it with `409 Conflict`. So do the writes of projects, access points, invitations and machine policies.
- The view import already reports a schema whose write ran out of retries as a per-file `Conflict` (`ViewImporter`, line 187).

The message of `SchemaConcurrencyException` (`Backend.Core/src/Configuring/SchemaConcurrencyException.cs`) is "Failed to update schema '…' in project '…' and view '…' after multiple retries (3) due to concurrent modifications.".

The OpenAPI descriptions of the six `409`s are inline strings. NSwag copies them into the messages of its exceptions. A changed description is a change of the contract: as in 424-59, it needs a new snapshot and a regeneration of both SDKs.

No test of `Api.Functions` checks the body of a `PUT` or `DELETE` concurrency `409`. `VersionRestoreHttpTests.Schema_ViolationsAndConcurrentChanges_AreConflicts` checks it for the restore. Its `ThrowingProxy` is a public nested class.

### Other clients

- The admin UI (`ui.admin/src/app/components/schemas/SchemaDetail.vue`, `versions/VersionsView.vue`) tells a compliance failure from any other `409` by `schemaErrors?.length`, not by the code. A toast shows only the message and the hint. A new code changes nothing there.
- The TypeScript SDK (`sdk.typescript/src/lib/errors.ts`) reads any `ErrorCode` into `errorCode`.
- The MCP server (`Mcp/src/Tools/ApiErrors.cs`) passes the code of both bodies on to the assistant.
- No test of the conformance suite, the admin UI or `Cli.AutomationTests` produces a schema concurrency `409`.

### Tests of sform

`Cli/test/Commands/SchemaOperationsTests.cs` (424-69, 424-215, 424-221):

| Case | Covered |
| --- | --- |
| Concurrent change on `set` | type only, without a code |
| Concurrent change on the save of `edit` | none |
| Concurrent change on `delete` | type only, without a code |
| Concurrent change on `restore` | none |
| Failed compliance check on `set` | type only |
| Failed compliance check on the save of `edit` | none |
| Failed compliance check on `restore` | all three layers |

The helpers `SetupSet`, `SetupGet`, `SetupEditor`, `Edit`, `SetupRestore` and `RestoreCommand` exist. `RecordingConsole` records `WriteImportant` as `! <text>` and the code line as plain `Error code: <code>`.

### Documentation

- `docs/Platform/Storyteller/definitions.md`, line 188: "`409` with `ErrorResponse` means a concurrent writer won the race after the retries.". Line 195, about the restore: "`409` with `ErrorCode` `Conflict`".
- The same file, line 352, about every write: "After that the call returns `409` with `ErrorResponse`.". Line 365, about the restore: "As a write: retried up to three times, then `409` with `ErrorCode` `Conflict`.". The two lines disagree.
- The CLI section (lines 225–233) already says that `sform` prints the error code when the response has one. It also says that the `409` of a concurrent change on `set`, `edit`, `delete` or `restore` exits with `2`.
- `docs/Platform/Storyteller/annotation-lifecycle.md`, line 355: the table of error codes. The row `Conflict` names configuration writes and version restores, not schema writes.

### The coding plan of CodeRabbit

CodeRabbit's plan, and the copy of it attached to the issue, were written against an older commit. That commit did not have 424-215. The plan proposes a new branch in `SchemaOperations.WriteApiError` for a `SchemaValidationErrorResponse` with a message and no entries, with exit code `1`. It also proposes a new test class and a new bullet in `definitions.md`.

This spec does not follow the plan's code. 424-215 already does what the branch would do, through `KeyValueConsoleExtensions.WriteApiError`. The exit code `1` would undo the mapping of 424-215, which gives every `4xx` the code `2`. The plan's test ideas are used, but in the existing test class: theories over the three layers, the save of `edit` with an edited document, the call order, a case with a code and a case of the compliance output.

## Proposed Changes

### 1. sform: no change of the source

The output and the exit code stay as 424-215 made them:

- a concurrent change prints `! <message>`, and `Error code: Conflict` once the server sends it (section 2), and exits with `2`;
- a failed compliance check prints the message, then `annotationKey (view)` and the messages of each entry, and exits with `2`.

On the exit code that the issue left open:

- **`2`, not `1`.** `1` tells a pipeline that `sform` crashed. Since 424-215, every `4xx` of every command is `2`, and the configuration writes give the same race (`409 Conflict`) the code `2`.
- **No dedicated retryable code.** `3` means a status that a retry may change (`408`, `429`, `5xx`). The conformance suite treats a `409` as final. The server has already retried three times. A new code just for the schema commands would break that contract. The message says what happened, and the user can run the command again.

### 2. API: `ErrorCode` `Conflict` on the schema `PUT`s and `DELETE`s

`Storyteller/Api.Functions/src/V1/ConfigurationSchemaHttp.cs`:

- A new private helper next to `ToConflictResult(SchemaValidationException)`:

  ```csharp
  // A write that lost to concurrent changes on every retry: 409 with ErrorCode Conflict, as every other conflict of the API.
  private static ConflictObjectResult ToConflictResult(SchemaConcurrencyException ex)
  {
      return new ConflictObjectResult(new ErrorResponse(ex.Message) { ErrorCode = ErrorCodes.Conflict });
  }
  ```

- The six catches of `SchemaConcurrencyException` return `ToConflictResult(ex)`. The restore (`ConfigurationSchemaHttp.Restore.cs`, line 174) uses the helper too, so all seven answers are built in one place.
- The message stays the message of the exception.

The contract does not change:

- The body is still an `ErrorResponse`, and its `ErrorCode` is an existing optional member. The `PUT`s keep declaring their `409` as `SchemaValidationErrorResponse`. That type also has `ErrorCode`, so the NSwag client reads the code into it.
- The OpenAPI descriptions stay as they are. They are still true ("A concurrent modification is returned as ErrorResponse.", "A concurrent modification prevented the deletion."). Changing them would require a new snapshot and a regeneration of both SDKs, as in 424-59, for no change of behaviour. A later regeneration can add "(ErrorCode Conflict)" to them, as the restore's description has.

Effects:

- `sform` prints `Error code: Conflict` under the message of a lost race on `set`, the save of `edit` and `delete`, as it already does for `restore`.
- The admin UI, the TypeScript SDK and the MCP server need no change. Their clients see `errorCode` `Conflict`.

### 3. Tests

**sform** (`Cli/test/Commands/SchemaOperationsTests.cs`, in place; no new class). The `409` of a `PUT` is built as the SDK throws it: an `ApiException<SchemaValidationErrorResponse>` whose message is the OpenAPI description, and whose result has a `Message`, an optional `ErrorCode` and no `Errors`. The strict mock of `ISchemasApiClient` fails a call to the wrong layer.

| Case | Layers | Expected |
| --- | --- | --- |
| `Set_ConcurrentChange_PrintsTheServerMessageAndTheCode` | all three (theory) | `! <message>`, `Error code: Conflict`, exit `2`, no `Error occurred:`, no OpenAPI description |
| `Set_ConcurrentChangeWithoutACode_PrintsTheServerMessage` (the current `Set_ConcurrentChange_PrintsTheServerMessage`, an API before this change) | all three (theory) | `! <message>` only, exit `2` |
| `Edit_ConcurrentChangeOnSave_PrintsTheServerMessageAndTheCode` | all three (theory) | the read, the editor and the save run once each, in this order; the save sends the edited document; the output as for `set`; no "has been saved" |
| `Set_FailedComplianceCheck_ListsTheConfigurations` (now a theory) | all three | unchanged: the message, `annotationKey (view)`, `  <message>`, exit `2` |
| `Edit_FailedComplianceCheckOnSave_ListsTheConfigurations` | all three (theory) | the same lines, exit `2` |
| `Delete_ConcurrentChange_PrintsTheMessageAndTheCode` (was `Delete_ConcurrentChange_PrintsTheMessage`) | all three (theory) | `! <message>`, `Error code: Conflict`, exit `2` |
| `Restore_ConcurrentChange_PrintsTheMessageAndTheCode` | all three (theory) | `! <message>`, `Error code: Conflict`, exit `2` |

A blank message is already covered by `Set_ErrorWithoutAMessage_PrintsTheStatus` ("The request failed with 409 Conflict." would be its line).

**API** (`Storyteller/Api.Functions/test/ConfigurationSchemaHttpTests.cs`): one theory over the six handlers. The schema service throws `SchemaConcurrencyException` (through `VersionRestoreHttpTests.ThrowingProxy`). The answer is a `ConflictObjectResult` with an `ErrorResponse` whose `ErrorCode` is `Conflict` and whose `Message` is the message of the exception. Each case fails on the current code: the code is `null`.

### 4. Documentation

- `docs/Platform/Storyteller/definitions.md`:
  - line 188: "`409` with `ErrorCode` `Conflict` (an `ErrorResponse`) means a concurrent writer won the race after the retries. That body is a different type from the compliance failure, which has no code but the list of entries.";
  - line 352: "After that the call returns `409` with `ErrorCode` `Conflict`.";
  - CLI section, line 230: name the code, "the `409 Conflict` of a concurrent change on `set`, `edit`, `delete` or `restore`". Add one sentence that the race prints the server's message and `Error code: Conflict`, and that the command can be run again on fresh data, as `--force` does not get past a lost race.
- `docs/Platform/Storyteller/annotation-lifecycle.md`, line 355: add the schema writes and deletes to the row `Conflict`.
- `docs/42for.net/cli/sform.md`, `mcp.md` and `conformance.md` are generic and stay as they are.

### 5. Out of scope

- **Templates.** `TemplateHttp` has the same gap. Its `PUT` (line 156), `PATCH` (line 234) and `DELETE` (line 285) catch `TemplateConcurrencyException` without a code, while the template restore sends `Conflict`. `docs/Platform/Storyteller/templating.md` (line 130) describes this correctly. The fix is the same, but it belongs to its own issue.
- **Option B in full**: a new OpenAPI type or description for the `409` of the schema `PUT`s, and a regeneration of both SDKs.
- **A retryable exit code** (section 1).
- **A retry in `sform`.** The server already retries three times.

### 6. Phases and commits

1. `docs`: this spec.
2. `test(platform)`: the tests of `sform` (section 3). They pass on the current code. They pin the acceptance of the issue, and the case with a code models the body of section 2.
3. `fix(platform)`: the code `Conflict` in the API with its tests (sections 2 and 3), and the documentation (section 4).
4. `docs`: the review.
