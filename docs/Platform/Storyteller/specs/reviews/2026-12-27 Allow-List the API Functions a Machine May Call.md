# Allow-List the API Functions a Machine May Call

## Overview

The review of [424-58](https://linear.app/424fun/issue/424-58/allow-list-the-api-endpoints-a-machine-may-call), which executes the whole plan of [2026-12-27 Allow-List the API Functions a Machine May Call.md](<../2026-12-27 Allow-List the API Functions a Machine May Call.md>). Every HTTP function of the Storyteller API now says whether a machine may call it, and a middleware refuses a machine every function that does not say yes. No function opened and no function closed: 100 of the 167 functions in `src/V1` are open to machines (91 need a scope, 8 are anonymous, 1 is the renewal of a certificate), and 67 are for users only. The numbers include the 13 functions that `main` gained before this was merged ([section 7](#7-the-rebase-onto-main-2026-12-30)). What changed is the default for a new function, from open to closed.

Paths are in `src/Platform/Storyteller/Api.Functions` unless noted.

## What Was Done

### 1. Two marks

`src/Security/MachineAllowedAttribute.cs` and `src/Security/UserOnlyAttribute.cs`, one of them on each of the 167 functions. The 25 functions that refuse in their own words take the text from one constant for the mark and for the handler, so the texts are the same as before. `EnsureUser` uses `UserOnlyAttribute.DefaultMachineMessage`.

### 2. `FunctionCallers`

As planned: `MayMachineCall` and `MachineRefusalOf`, with the four functions of the OpenAPI extension listed by name. The scan for `[Function]` methods moved from `FunctionTransactionNames` to `src/ApiFunctions.cs`, which `FunctionCallers`, `FunctionTransactionNames` and `OperationAccess` share.

### 3. `MachineAllowListMiddleware`

`src/Security/MachineAllowListMiddleware.cs`, between `BearerAuthenticationMiddleware` and `ActorRestrictionMiddleware`. `Program.cs` calls `UseApiMiddlewares` (`src/ApiMiddlewares.cs`), which registers all middlewares.

- The warning in the log names the function and the machine. The plan also named the method; a function has its own name per operation, so the method would say nothing more.
- The refusal comes before the arguments of the function are bound. Nothing changes for a client: each function for users only already refused a machine before it read a body.

### 4. The OpenAPI document reads the marks

`OperationAccess.Machines` replaced `OperationAccess.UserOnly`, and `MachineSecurityRequirementDocumentFilter` adds the machine credentials only to these operations. The exported document equals `open.api.v0.10.110.json` except its version number, so the SDKs are not generated again.

### 5. Tests

- `FunctionCallersTests`: every HTTP function the worker tells the host about has exactly one mark, timers and queue functions have none, and the own texts are the expected ones.
- `OpenApiExportTests.MarksOfTheFunctions_MatchTheTablesOfTheTests`: the marks equal the hand-written tables of who may call an operation.
- `MachineAllowListMiddlewareTests` and `ApiMiddlewaresTests`: the middleware alone, and the order of the registration.
- `TenantIsolation/MachineAllowListHttpTests`: each function for users only refuses a machine with its text, in the middleware and again in the handler without the middleware; each anonymous function still answers a machine. The machines are of four of the five credential kinds (API key, certificate, client credentials, federated). The plan said every kind; a certificate together with an API key is missing, because the callers of the tenant isolation tests do not have it. The authentication stores the same machine identity for it, which is all the middleware reads.
- The tenant isolation tests run the registration of the API (`UseApiMiddlewares`) instead of a list of their own, with the real function names.

### 6. Documentation

`docs/Platform/Storyteller/authentication.md` has the section "Functions open to machines": the marks, the order of the middlewares, what is open, which checks of the handlers are the only ones and which are the second line, and what a new function needs. The passages on the OpenAPI security requirements, the scopes, the routes for users only and "401 and 403" refer to it, and so do `access.md`, `annotation-lifecycle.md` and `CLAUDE.md`.

### 7. The rebase onto `main`, 2026-12-30

The branch started from `df7b49db5`. These pull requests were merged since and touch the API:

| Pull request | What it means here |
|---|---|
| #251 (424-241) | `RouteNameMiddleware`, which `main` registered in `Program.cs`, is registered in `UseApiMiddlewares`, at the same place: after `TransportSecurityMiddleware` and before the authentication. So a route that names no organization, project or view answers `400 InvalidName` to a machine too, also on a function for users only. |
| #256 (424-390) | 11 functions, all `[UserOnly]`: the six of `DeletionHttp` with the default text, the five of `ViewDeletionHttp` with "Managing views needs a user with the Administrator role." `GetViews` stays open, and its new mode `includeDeleted=true` is for users only, checked in the handler like `discover=true`. |
| #295 (424-458) | `SetOrganizationType` and `GetOrganizationFeatures`, both `[UserOnly]` with the texts of their handlers, now one constant each. A machine whose kind the plan no longer includes gets `403 FeatureNotInPlan` from the authentication (API keys and certificates), so before the allow-list. |
| #247, #248, #249, #297 | No new function and no new middleware. |

Each handler was read before its function was marked, and all 13 refuse a machine before they call a service. `DeletionTimer` is a timer and has no mark. The tables of `main` in `OpenApiExportTests` and `TenantRoutes` already had the 13 functions; `FunctionCallersTests` got the seven own texts, and `ApiMiddlewaresTests` the new middleware.

Two open pull requests add functions and need the marks when they are merged: #255 (change events) and #220 (the inbox of a view). Each has a comment with what to change.

## Decisions to know

- **The transfers stay open.** The issue lists the export and import of a view and of key/values as "not open". 424-57 and 424-79 decided later that a machine with `Configuration.Transfer` may call them, so they are marked `[MachineAllowed]`.
- **The checks in the handlers stay.** For a user's token `EnsureUser` is the only check that it acts for a user. For a machine it is the second line.

## What the review changed

Three independent readers looked at security, correctness and documentation, and each finding was checked again before it was fixed.

- The reader for security compared the mark of every function with what its handler does on `main` and found no difference.
- `TenantPipeline` could not read the answer of a function that is not asynchronous, and the test of the anonymous functions took the resulting error for an answer. The pipeline reads both now, and the test compares the status with the one of a request without credentials.
- Four passages of the new documentation were too broad: the discovery of views and the permanent delete of a key/value are modes of open functions, the renewal of a certificate needs no scope, and the OpenAPI filter skips anonymous operations. A draft of this review also claimed a change of status codes that never happened.

## Verification

- After the rebase the unit tests of the API pass: 9581 in Debug, 9580 in Release, where one is skipped. The Aspire host, which references the API, builds.
- Before the rebase, six deliberate breaks each failed the tests: a mark removed, a function for users only marked `[MachineAllowed]`, both marks on one function, the middleware not registered, the middleware registered before the authentication, and the check of `discover=true` removed.
- Before the rebase, a local Functions host with a Debug build, without a database: a machine got `403` with the right text from `GetAccount`, `GetProjects`, `PostMachines` and `PurgeAnnotation`, and the same answers as everybody from the running build, the sign-in configuration, the OpenAPI document and the token endpoints. A user got past the middleware everywhere.
- Not run: the Cosmos DB suites, which the change does not touch, and the automation tests against a deployed API.

`AnnotationsHttpTests.Responsibilities_NameQuery_IsNoLongerAServerError` failed three times in Release while other builds or tests used the CPU, and passes when it runs alone. The match of a name has a limit of 50 ms (`NameQuery.MatchTimeout`), which this change does not touch.
