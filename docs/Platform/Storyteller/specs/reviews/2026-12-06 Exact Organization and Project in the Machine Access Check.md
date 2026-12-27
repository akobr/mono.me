# Exact Organization and Project in the Machine Access Check

Linear: [424-241](https://linear.app/424fun/issue/424-241/arch-the-machine-access-check-splits-orgproject-from-the-route-and).

## Overview

This review covers all three phases of [the spec](../2026-12-06%20Exact%20Organization%20and%20Project%20in%20the%20Machine%20Access%20Check.md).
The machine access check no longer joins `"{organization}.{project}"` and splits it again, so a machine of `acme/app` can no
longer pass `PUT /v1/acme.app/x/prod/key-values/k` as `acme/app` and write into a made-up organization `acme.app`. Three
things close it, each on its own:

1. Every route's organization and project must be names (the name rules), and its view one segment of a key. A new
   middleware checks them before any credential or storage is read and answers `400 InvalidName`.
2. The access checks take the handler's organization and project as they are and check the names again.
3. A machine acts only in the project its credentials were issued for. API keys and certificates now keep their
   organization and project for the request, as Storyteller tokens already did. Every machine except a client-credentials
   one must name exactly that project in its route (ordinal, `401` before anything of the route's project is read), and a
   machine without one is refused.

An independent review of the branch confirmed no security problem and four low findings, all fixed (section 11). The API
tests pass in Release and Debug (5153 each, 1 skipped by design in Release), and so do the MCP server's (813).

## What Was Done

### 1. `Security/RouteNames.cs` (new)

- `IsValid(parameter, value)`: organization and project by `NameRules.IsValidName` (the pattern, not the reserved words);
  view and `viewTo` by `IsViewSegment` (1 to 128 characters without `.`, `/`, `\`, `?`, `#`, white space or control
  characters, the rule of the federated token exchange).
- `Ensure(parameter, value)`, `EnsureOrganization` and `EnsureOrganizationAndProject` throw `InvalidInputException` with
  `ErrorCodes.InvalidName`. The message names the parameter and the value (cut at 70 characters).
- `Of(functionName)`: the name parameters of a function's route, read once from `FunctionTransactionNames.All` (the
  normalized templates of every `[HttpTrigger]`), in route order. A map that cannot be built throws on every call, so the
  gate fails closed.
- `Exempt`: `PostMachineToken`.

Deviation: the spec named `EnsureOrganization`, `EnsureProject` and `EnsureView(name, parameter)`. The code has
`Ensure(parameter, value)`, `EnsureOrganization` and `EnsureOrganizationAndProject`, because every caller checks the
organization with the project.

### 2. `Security/RouteNameMiddleware.cs` (new)

It reads each name parameter of the function's route from `context.BindingContext.BindingData` and ensures it; a parameter
without a value is refused (fail closed). `Program.cs` registers it after `TransportSecurityMiddleware` and before
`MachineAuthenticationMiddleware`. The review traced the worker and host sources: route values are in the trigger metadata
under the template's names as strings (also for constrained parameters), the worker's dictionary ignores case, handlers bind
their `string organization` and friends from the same dictionary, and the host writes route values after the query and
body values, so neither can shadow them.

### 3. The access checks check the names again

`CheckAccessAsync`, `CheckUserAccessToProjectAsync`, `CheckUserAccessToOrganizationAsync` and `GetSecretRightsAsync` call
`RouteNames.Ensure*` first. In Phase 1 the guard sat in the public `CheckAccessTo*Async` helpers; Phase 2 moved it into the
private `CheckAccessAsync`, which now takes the values separately.

### 4. Tests of Phase 1

- `RouteNameMiddlewareTests` (31 tests): valid names, legacy views (`Prod`, `eu_prod`, `x`, `usage`), invalid organizations
  and projects (dotted, upper case, one character, empty, white space, 64 characters), invalid views and `viewTo`, the
  128-character bound, a missing value, a non-string value, a query value of the same name (not checked), the token
  endpoint, functions without names and non-HTTP functions, all through `ExceptionHandlingMiddleware`.
- The map tests are in the same class (`EveryRouteWithAnOrganization_HasItsNamesInTheMap`,
  `ExemptFunctions_AreFunctionsOfTheApiWithAnOrganization`), not in a separate `RouteNamesTests` as the spec planned.
- `TestFunctionContext` has a settable `BindingData` (`TestBindingContext`).
- `TenantIsolation`: `TenantPipeline` runs `RouteNameMiddleware` with the function's name (`NamedFunctionDefinition`) and its
  route values as binding data. `TenantTarget` has an optional view and `IsRefusedByNameOn(route)`. The case variants and
  dotted values of B now expect `400 InvalidName` with nothing reached. The new `PhantomsOfA` (`acme.app`/`x`,
  `acme.app`/`billing`, `acme`/`app.x`, `acme`/`app.rst`, `ACME`/`app`, view `default.rst`) run against every function
  whose route names an organization, for every caller (720 cases). With the name rule turned off they fail, for every kind
  of machine and for users.

### 5. `MachineAuthenticationMiddleware`

It stores the reconciled organization and project as `MachineOrganization` and `MachineProject` (from the API key, the
certificate's SAN, or the API key with a shared certificate). It still sets no `MachineCredentialKind`.
`FunctionContextItemKeys` documents which identities have the items.

### 6. `Security/MachineCredentialScope.cs` (new, internal)

`IsIssuedFor(context, organization, project)` and `EnsureIssuedFor(context, machineId, organization, project)` (throws
`SecurityTokenException`, `401`). A `ClientCredentials` kind passes; every other machine needs both items, equal to the
route ordinally.

### 7. `CheckAccessAsync` with separate values

- The signature takes `organization` and `project`; the split, the unreachable `< 2` branch and the joined message are gone.
  Only the user branch joins the key, for the exact lookup in the account's access map.
- Order for machines: the names, `MachineCredentialScope`, the federated check or the point read
  `GetMachineAccessAsync(organization, project, appId)`, `MachineCredentialPolicy` for the same values, the restriction, the
  scopes.
- `FederatedMachineAccess.EnsureAllowedAsync` calls `MachineCredentialScope` instead of its own `OrdinalIgnoreCase`
  comparison.
- `GetSecretRightsAsync` calls `MachineCredentialScope` before its fallback read and before it reads the key/value policy.

### 8. `CertificatesHttp.PostRenewCertificate`

After the id check, `MachineCredentialScope.IsIssuedFor` must hold, or the renewal answers `401` (logged as a warning)
before the renewal service.

### 9. Tests of Phase 2

- `TestRequests.Machine` and `MachineCarrying` take `organization` and `project` (`acme`/`billing` by default, `null` for
  none). `MachineAccessCheckTests` (route `acme/web`), `ViewsHttpTests`, `ProjectSettingsHttpTests` and
  `ViewTransferHttpTests` pass their own project.
- `MachineAuthenticationMiddlewareTests`: the items for an API key, a certificate, a certificate with an API key, a shared
  certificate with an API key, and the SAN of a certificate; none after a refusal.
- `MachineAccessCheckTests`, for every reach: credentials of another organization or project (`globex`, `billing`, `ACME`,
  `Web`, `acme.web`) give `401` with no read; credentials without a project (no kind, ApiKey, Federated, one item only) give
  `401` with no read; a client-credentials machine is read at `acme/web/machine-1` and its policy at `acme/web`; the routes
  of the issue (`acme.web`/`x`, `acme`/`web.x`, `acme`/`web.rst`, `ACME`, `x`, empty) give `400 InvalidName` with no read,
  for machines and users, also through `CheckUserAccessToProjectAsync`, `CheckUserAccessToOrganizationAsync` and
  `GetSecretRightsAsync`.
- `MachineAccessRulesTests.Federated_ProjectNames_CompareOrdinally` replaces `Federated_ProjectNames_CompareIgnoringCase`.
- `SecretRightsTests.Machine_OfAnotherProject_IsUnauthorizedBeforeAnyRead` and two renewal tests in `CertificatesHttpTests`.
- `TenantIsolationHttpTests`: the certificate renewal reaches its service only for A; B by its name gets `401`.

### 10. Documentation

- `access.md`: "Names in routes" under `## Names`, the legacy organizations and views, the `PUT …/views/{view}` note, the
  tenant isolation tests, the `InvalidName` row.
- `annotation-lifecycle.md`: the gate (exact names, the credential's project), the targets of the tenant isolation tests,
  `InvalidName` in the error codes.
- `authentication.md`: "A machine acts only in its own project", the six-step order of the machine checks, the ordinal
  comparison of federated tokens, the membership read, the rows of `ApiKey`, `Certificate` and `Federated`, and the `401` and
  `403` rows.
- `data-sets.md` (an existing organization that breaks the rules), and the public `docs/42for.net/platform/using-the-platform.md`.
- The 424-230 review got a dated note under its claim "no API path reaches the storage for an organization without an access
  point"; its text stays as written.

### 11. Fixes after the review of the branch

Four reviewers (security, the Functions runtime, compatibility, tests and docs) and a verifier read the branch. Confirmed and
fixed (all low):

- **The new 400 was not documented on 20 operations**, so the MCP server, whose SDK throws a plain `ApiException` for an
  undocumented status, answered "The API refused the request as invalid." without the `ErrorCode` (`list_views` of `Acme`).
  - `OpenApi/Filters/InvalidNameResponseDocumentFilter.cs` (new, registered after `ForbiddenResponseDocumentFilter`) adds a
    `400` with an `ErrorResponse` and `Descriptions.ResponseInvalidName` to every operation whose path names an
    organization and that declares no `400`, except `ExchangeMachineToken`. Tests: `InvalidNameResponseDocumentFilterTests`
    and `OpenApiExportTests.Document_EveryOperationOfAnOrganization_DocumentsBadRequest` on the rendered document;
    `Document_ProjectSettingsOperations_ArePublished` now expects the `400` of `GetProjectSettings`.
  - `Mcp/src/Tools/ApiErrors.cs` reads `ErrorCode`, `Message` and `Hint` (never `Error` or `Details`) from the JSON body of a
    plain `400`, so the message is right before the SDKs are regenerated. Tests in `ApiErrorsTests`.
- **The review document was missing**: this file.
- **`annotation-lifecycle.md` said "every function"**: the `400` applies to the functions whose route names an organization;
  the `{key}` routes lower-case the key and refuse B's variants as B.
- **The view rule was stated as "no dot"** in three places: they now say "one segment of a key" and point at the rule;
  the message of `RouteNames` names the backslash and control characters too.

Refuted: a client-credentials token matching a machine document of another kind (it needs the provider to issue a client
id equal to another project's machine id; all are generated), the reliance on route values in the binding data (traced in
the sources; a failure would refuse every request, not leak), the cached failure of the map (deterministic, fails closed),
the legacy exemption on project creation (out of scope), no test pinning the registration in `Program.cs` (no middleware
has one), the credential check not shown through the tenant pipeline (covered by the unit tests above), and two wording
points of `authentication.md` already stated elsewhere in it.

### 12. Fixes after the reviews of the pull request (2026-12-27)

CodeRabbit (two findings) and Grok (two important points, nine nits) reviewed the pull request. Each point was checked
against the code, and the ones about the host against the real Functions host. Four hold:

- **A bearer machine without a credential kind became `ClientCredentials`** (Grok). `BearerAuthenticationMiddleware` filled
  the kind in, and that kind is the one `MachineCredentialScope` exempts, so a new validator that forgot it would have
  skipped the project of the credentials. No validator did so wrongly: the four results without a kind (Entra ID twice,
  AuthKit, Keycloak) are client credentials.
  - The three providers now name `ClientCredentials` themselves, and the middleware refuses a machine without a kind with an
    `InvalidOperationException` (`500`, a fault of the validator) before it stores any identity, also for the tokens that a
    Debug build decodes.
  - Tests: `Invoke_MachineResultWithoutAKind_IsRefused` (it failed before the change), and the kind in the tests of each
    provider.
- **"Before any read" was too strong** (CodeRabbit). Checking the credentials reads their own records and the policy of
  their own project first. `authentication.md`, `annotation-lifecycle.md` and the comments now say "before anything of the
  route's project is read".
- **A certificate and an API key were compared ignoring case** (Grok, a nit). `Acme` and `acme` are two organizations, so with
  an organization from before the name rules a shared certificate of one was the certificate half of a login for a machine of
  the other, also for the secrets of a project that delivers them only with a certificate. The five comparisons in
  `MachineAuthenticationMiddleware` are ordinal now, although the spec left them out of scope. Both names come from exact
  reads of stored records, so no other login changes. Tests: `SharedCertificate_OfAProjectThatDiffersByCase_IsUnauthorized` and
  `MachineCertificate_ThatDiffersFromTheKeyByCase_IsUnauthorized` (all five cases passed the middleware before the change).
- **The check before the deployment covered views only** (Grok). It now covers organizations and projects too (see "Left for
  later"), and finds what the bug may have written.

Checked and not changed:

- *A message with a timestamp is lost in the MCP server's reading of a `400` body* (CodeRabbit): only a text that is nothing
  but an ISO date becomes a date token, and no message of the API is one. The proposed `JsonLoadSettings.DateParseHandling`
  does not exist in Newtonsoft.Json 13.0.4.
- *Confirm that the real host passes the route values* (Grok): confirmed with Core Tools 4.15.2 and the Release build.
  Valid names get `401` without credentials; `acme.app`, `acme%2Eapp`, `app.rst`, `ACME` and the view `prod.eu` get
  `400 InvalidName`, also on a route with a constraint; a query value of the same name neither hides nor breaks a route
  value; `Prod` passes. The deployment's smoke read sends a valid route through the middleware and rolls back when it fails.
- *The weaker name check of the token endpoint*: the exchange reads the access point by the exact names before it issues
  anything, so only a project that exists gets a token. For one from before the name rules the token is of no use: every route
  of it answers `400`, and the token is refused in every other project.
- *The exempt function in two places* (its function name and its operation id, compared by a test), *an unknown function in
  `RouteNames.Of`* (its comment says when the list is empty), *an optional `{view?}`* (no route has one, and refusing a
  missing view is meant), *the allocation of `IsViewSegment`* (one small enumerator per request), *a surrogate pair cut at 70
  characters* (the answer shows U+FFFD; the request is refused as it should be), and *the MCP fallback for every `4xx`* (not
  part of this change; the others keep their fixed messages).

## Validation

- `dotnet test --project src/Platform/Storyteller/Api.Functions/test -c Release`: 5153 total, 5152 passed, 1 skipped
  (`EntryPoint_OfADebugBuildOutsideDevelopment_RefusesToStart`, Debug only).
- `dotnet test --project src/Platform/Storyteller/Api.Functions/test -c Debug`: 5153 passed.
- `dotnet test --project src/Platform/Storyteller/Mcp/test -c Release`: 813 passed.
- After the rebase onto `main` and section 12 (2026-12-27): `Api.Functions/test` 5577 in Release (1 skipped) and in Debug,
  and the tests of `Access.AuthKit`, `Access.AzureAd`, `Access.Keycloak` and `Access.Federation`, all passing.
- The phantom targets of the tenant isolation tests failed with the name rule switched off (a temporary local change, not
  committed), for every kind of machine and for users.

## Left for later

- Export the OpenAPI document and regenerate the SDKs, so the C# and TypeScript clients get a typed `ErrorResponse` for the
  `400` of the 20 operations above.
- Before the deployment, a look at production for names that become unreachable. Organizations and projects should all follow
  the rules (new ones are checked since 2026-10-10, and the current layout was seeded after that); these queries, which were
  not run here, show it:
  - `core`: `SELECT VALUE c.id FROM c WHERE c.PartitionKey = 'access' AND STARTSWITH(c.id, 'apt.')` lists every organization
    (`apt.{organization}`) and project (`apt.{organization}.{project}`). Machines, their API keys and certificates exist only
    in these projects.
  - `organizations`: `SELECT DISTINCT c.Organization, c.ProjectName, c.ViewName FROM c` lists where data is. A view that is
    not one segment of a key becomes unreachable. A row with a `ProjectName` whose organization and project have no access
    point is data that a machine wrote through the bug of this issue. Rows without a `ProjectName` are machines, certificates,
    issuers, views and the access audit, which are normal. The bug is open until the deployment, so run this query again
    after it.
  - No route reaches such data any more: look at it, then delete it in the database. If it holds `Standard` secrets, the
    Standard vault also has a key for the made-up project, `kek-` and the first 32 hexadecimal digits of the SHA-256 of
    `{organization}/{project}`.
- Checking the stored kind of a client-credentials machine, as for federated machines (defence in depth; not exploitable
  while machine ids are generated).
- The items of the spec's Out of scope: the `{key}` access point routes, stricter stores, and the legacy exemptions on
  creation.
