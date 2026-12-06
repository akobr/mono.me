# Exact Organization and Project in the Machine Access Check

Linear: [424-241](https://linear.app/424fun/issue/424-241/arch-the-machine-access-check-splits-orgproject-from-the-route-and).

Line numbers refer to the tree this plan was written against (`63ed4d860`). No application code is changed by this document.

## Problem

Since every organization lives in the one shared `organizations` container (424-230), the access checks of the API are the
only thing between tenants, and the storage accepts any organization name it is given. The check of machines does not use
the organization and project the handler uses:

- `CheckAccessAsync` gets one joined string `"{organization}.{project}"`, splits it on every `.` and looks the machine up in
  the first two segments. The handler then reads and writes the full route values.
- A machine of `acme/app` with `ConfigurationWrite` calls `PUT /v1/acme.app/x/prod/key-values/k`. The check builds
  `acme.app.x`, splits it, finds the machine in `acme`/`app` and passes. The handler stores the pair in organization
  `acme.app`, project `x`: an organization with no access point. It is not in the organization catalog (dotted keys are
  skipped), so the key/value usage snapshot never counts it, nobody can list or delete it, and it gets the default key/value
  policy instead of the real project's.
- The dotted project is the same escape inside the machine's own organization: route `acme`/`app.rst` passes as `acme`/`app`,
  and the key/value audit and usage of the phantom project `app.rst` land in the partitions `app.rst.audit` and
  `app.rst.usage`, which are the real project's annotation partitions of the responsibilities `audit` and `usage`.
- The organization and project an API key or a certificate belongs to are worked out by `MachineAuthenticationMiddleware`
  and then dropped, so nothing matches the credential's own organization to the route. Keeping a machine in its own tenant
  rests only on machine ids being unique across the platform.
- A Storyteller token of a federated machine names its project, but `FederatedMachineAccess` compares it with the split
  segments, not the route, so a federated machine escapes the same way.

This contradicts `annotation-lifecycle.md` ("a machine is a point read in its own organization") and the 424-230 review
("no API path reaches the storage for an organization without an access point").

## Current State

### The machine access check

`src/Platform/Storyteller/Api.Functions/src/Security/HttpRequestDataExtensions.cs`:

- `:343-351` `CheckUserAccessToProjectAsync`, `:356-366` `CheckAccessToProjectAsync`, `:370-380`
  `CheckAccessToProjectMetadataAsync`, `:385-396` `CheckAccessToAnnotationAsync` and `:401-412` `CheckAccessToAnnotationsAsync`
  join `$"{organization}.{project}"`.
- `:559-604` `CheckAccessAsync`: `:570` splits the key on `.`, `:572-575` an unreachable `< 2` branch, `:578-581` the federated
  check or the point read `GetMachineAccessAsync(segments[0], segments[1], appId)`, `:584` keeps the machine as
  `StoredMachine`, `:586` `MachineCredentialPolicy.EnsureAllowedAsync(…, segments[0], segments[1])`, then the restriction and
  the scopes. Users go to `CheckUserAccessAsync` with the joined key (`:602`); `GetAccountRoleAsync` is an exact lookup in the
  account's access map (`Backend.CosmosDb/src/Accessing/CosmosAccessService.cs:104-114`), so users are not affected.
- `:162-186` `GetSecretRightsAsync` for a machine: `:175` the stored machine of the access check, or a point read at the route
  values; `:182` the key/value policy of the route values. `:199` joins the key for users.
- `:334-341` `CheckUserAccessToOrganizationAsync` has no callers.

### Where a machine's organization and project come from

| Kind | Proven by | Organization and project |
| --- | --- | --- |
| ApiKey, Certificate, CertificateAndApiKey | `MachineAuthenticationMiddleware.cs:77-167` | Worked out at `:104-167` (the key's `org:project:id`, the certificate's SAN; a shared certificate takes them from the API key), used only for the policy at `:195`; `:228-234` store only the claims, `MachineIdentity` and the thumbprint. No `MachineCredentialKind` item is set. |
| Federated | `BearerAuthenticationMiddleware.cs:322-339` | `MachineOrganization` and `MachineProject` items from the Storyteller token, compared by `FederatedMachineAccess.cs:33-37, :54-59` with `OrdinalIgnoreCase`. |
| ClientCredentials (Entra ID, AuthKit, Keycloak) | `BearerAuthenticationMiddleware.cs:322-339` | None: the token names only the client id. The machine is found by its id in the route's project. |

Every validator ends in an exact Cosmos DB read (point read or a query in the partition `(organization, "{project}.access")`),
so the organization and project of a credential are exact copies of the names the machine was created with.

### Route names

- `src/Platform/Storyteller/Backend.Core/src/NameRules.cs:10` `Pattern = ^[a-z0-9][a-z0-9-]{1,62}\z`. Names are checked only
  when something is created (`CosmosAccessService.cs:988-995`, `CosmosViewService.cs:54, :91`). Route values are never checked.
- `Api.Functions/src/Definitions.cs:27` the route constraint of `{organization}` only refuses `access`; `:10-14` constraints must
  hold no braces, so the pattern cannot be one, and a constraint miss answers `404`, not `400 InvalidName`.
- Route parameters with names: `{organization}`, `{project}`, `{view}` and `{viewTo}` (`Definitions.cs:486-498`).
- Views are implicit (`docs/Platform/Storyteller/access.md:22`): a write creates one, and a legacy view that breaks the name
  rules (`Prod`) is documented as working (`access.md:30`). Every database of the current layout was seeded after the name
  rules (2026-10-10; the shared container of 424-230 needs a fresh seed), and every seeded or configured organization and
  project follows them.
- No middleware reads route values. The worker binds the route parameters of a handler from
  `FunctionContext.BindingContext.BindingData`, by name; `ErrorReporting/FunctionTransactionNames.cs` already reads the route
  template of every function from its `[HttpTrigger]`.
- The machine token endpoint `v1/{organization}/{project}/access/token` (`V1/FederationHttp.cs:341-377`) is anonymous and
  answers every refusal as an OAuth `400 invalid_request`; its service refuses dotted segments itself
  (`Access.Federation/src/FederatedTokenExchangeService.cs:228-234`).

### Machine-reachable handlers outside `CheckAccessAsync`

- `V1/CertificatesHttp.cs:53-122` `PostRenewCertificate`: requires the route `{id}` to be the machine (`:68`) and a presenting
  certificate, then `RenewAsync(route organization, project, id, thumbprint)` (`:89`). The route's organization and project are
  never compared with the certificate's.
- `PostMachineToken` above.

### Tests

- `Api.Functions/test/TenantIsolation/TenantIsolationHttpTests.cs:11` leaves "dotted route values inside A's own organization"
  to this issue. `RoutesOfB` (`:18-26`) holds B's name, case variants and dotted values containing B; all are expected to be
  refused with `401` (machine) or `403` (user).
- `TenantPipeline.cs:31-77` runs ExceptionHandling, TransportSecurity, MachineAuthentication and BearerAuthentication around the
  real handler; `TestFunctionContext.cs:21` throws on `BindingContext`.
- `MachineAccessCheckTests.MachineDocuments` (`:768-791`) records the machine reads; `TestRequests.Machine` and
  `MachineCarrying` (`TestRequests.cs:97-136`) set only `MachineIdentity` and an optional kind.
- `MachineAccessRulesTests.Federated_ProjectNames_CompareIgnoringCase` (`:195-202`) asserts the case-insensitive comparison.

## Proposed Changes

### Phase 1: Names in routes

#### 1. `Security/RouteNames.cs` (new, public static)

The rules of names in a route and the map of which functions have which:

- Organization and project: `NameRules.IsValidName` (the pattern only, not the reserved words: `usage` and the like are
  already kept off by the route constraints, and a reserved word is a valid address of an existing project).
- View (`{view}`, `{viewTo}`): one segment of a key, so 1 to 128 characters without `.`, `/`, `\`, `?`, `#`, white space or
  control characters (the rule of the federated token exchange). A legacy view such as `Prod` stays reachable; new views keep
  the full rule where they are registered. A dotted view would make the ids `{view}.{annotationKey}` ambiguous.
- `EnsureOrganization`, `EnsureProject`, `EnsureView(name, parameter)` throw `InvalidInputException` with
  `ErrorCodes.InvalidName` (`400`), naming the parameter.
- `Of(functionName)`: the name parameters of a function's route template, from `FunctionTransactionNames.All` (normalized
  templates); empty for functions without a route, of other assemblies, and for the exempt functions.
- `Exempt`: `PostMachineToken` only, whose OAuth contract answers `invalid_request` and whose service checks the segments.

#### 2. `Security/RouteNameMiddleware.cs` (new)

For an HTTP function with name parameters, reads each value from `context.BindingContext.BindingData` (the source the handler's
parameters are bound from) and ensures it; a missing value is refused like an invalid one (fail closed). Registered in
`Program.cs` after `TransportSecurityMiddleware` and before `MachineAuthenticationMiddleware`: inside
`ExceptionHandlingMiddleware`, which answers the `400`, and before anything reads a credential or storage. It runs in every
build and for anonymous requests: the answer is about the address only and reveals nothing about tenants.

#### 3. The access checks ensure the names again

`CheckAccessAsync`, `CheckUserAccessToProjectAsync`, `CheckUserAccessToOrganizationAsync` and `GetSecretRightsAsync` call
`RouteNames.EnsureOrganization` and `EnsureProject` first, so a handler called outside the pipeline (or a function added to the
exempt set by mistake) keeps the rule.

#### 4. Tests

- `RouteNameMiddlewareTests`: valid names pass; a dotted, upper-case, one-character or missing organization or project, and a
  dotted view or `viewTo`, answer `400 InvalidName` through `ExceptionHandlingMiddleware` without calling the next middleware;
  a function without names, the token endpoint and a non-HTTP function pass; a query value named `project` is not checked.
- `RouteNamesTests`: every function whose template has `{organization}` has its names in the map, except the exempt ones; the
  exempt names are functions of the API.
- Test doubles: `TestFunctionContext` gets a settable `BindingData` (`TestBindingContext`).

### Phase 2: The credential's organization and project

#### 5. `MachineAuthenticationMiddleware`

Stores the reconciled `organization` and `project` as `MachineOrganization` and `MachineProject` next to `MachineIdentity`.
`FunctionContextItemKeys` documents that every machine identity except a client-credentials token has them.

#### 6. `Security/MachineCredentialScope.cs` (new, internal static)

`EnsureIssuedFor(context, machineId, organization, project)`: a machine whose kind is `ClientCredentials` passes (its token
names no project; its machine document is read in the route's project only). Every other machine needs both items and an
exact, ordinal match with the route, else `SecurityTokenException` (`401`). Missing items are refused: fail closed, so a new
way of authenticating machines cannot forget them. `IsIssuedFor` is the same as a bool.

#### 7. `CheckAccessAsync` with separate values

- The helpers pass `organization` and `project` as they are; `CheckAccessAsync` takes them separately and builds the joined key
  only for the account's access map. No split.
- Machines: the names (3), then `MachineCredentialScope.EnsureIssuedFor` before any read, then the federated check or the
  point read `GetMachineAccessAsync(organization, project, appId)`, then `MachineCredentialPolicy` for the same values.
- `FederatedMachineAccess.EnsureAllowedAsync` uses `MachineCredentialScope` instead of its own case-insensitive comparison.
- `GetSecretRightsAsync` ensures the credential's scope before its fallback read and before it reads the key/value policy.

#### 8. `CertificatesHttp.PostRenewCertificate`

After the id check, a certificate whose organization and project are not the route's answers `401`, before the renewal service.

#### 9. Tests

- `MachineAuthenticationMiddlewareTests`: the items for an API key, a machine certificate, a certificate with an API key and a
  shared certificate with an API key.
- `MachineAccessCheckTests`: for every reach, an API key machine whose credential names another organization or project is
  refused with `401` and no read; a credential without the items is refused; a client-credentials machine is read at the route
  values exactly; the issue's routes (`acme.app`/`x`, `acme`/`app.x`) are refused with `400 InvalidName` and no read, for
  machines and users.
- `MachineAccessRulesTests`: the federated comparison is ordinal (the case test is inverted).
- `SecretRightsTests` and the renewal tests: a credential of another project is refused before any read.
- `TestRequests.Machine` and `MachineCarrying` take the credential's organization and project (default `acme`/`billing`, `null`
  for none); tests whose routes name other projects pass theirs.
- `TenantIsolation`: the pipeline runs `RouteNameMiddleware` with the function's name and route values. Targets carry their
  expected refusal: B by its name stays `401`/`403`; the case variants and dotted values of B, and the new targets of A's own
  organization (`acme.app`/`x`, `acme.app`/`billing`, `acme`/`app.x`, `acme`/`app.rst`, `ACME`/`app`, a dotted view) answer
  `400 InvalidName` with nothing reached, for every caller and function except the token endpoint. The certificate renewal
  reaches its service only for A.

### Phase 3: Documentation

#### 10. `docs/Platform/Storyteller`

- `access.md`: names in routes (`## Names`, the error table), legacy names (organizations and projects that break the rule are
  no longer reachable; views keep a weaker rule), the tenant isolation tests.
- `annotation-lifecycle.md:165-167`: the gate is the exact organization and project of the route, with the credential's own
  for machines; the targets of the tenant isolation tests; `InvalidName` in the error codes.
- `authentication.md`: the order of the machine checks, the rows of the credential kinds (the route must be the credential's
  project, ordinal), the `401`/`403` table and the case-insensitive comparison of federated tokens.
- The 424-230 review (`specs/reviews/2026-11-10 Review Findings of Shared Organization Container.md:43`) gets a dated note that
  424-241 corrected it; the text above it stays as written.

## Decisions

- **A middleware plus a guard in the checks.** The middleware is the one place that answers `400 InvalidName`, before any
  credential or storage read and for every function, also those outside `CheckAccessAsync` (renewal) and the user-only ones.
  The guard in the checks costs nothing and keeps the rule where the values are used.
- **The full rule for organizations and projects, a weaker one for views.** No database of the current layout holds an
  organization or project that breaks the rule, and their names are the tenant boundary. Views were never checked on writes
  and a legacy view is documented, so only what makes keys ambiguous (the dot and friends) is refused there.
- **Fail closed for machines without a credential scope.** Production sets the items for every kind but client credentials;
  a missing item is a bug, and refusing it is safe.
- **Ordinal.** Credentials are exact copies of the stored names and routes are lower case after the name check, so ordinal and
  case-insensitive agree for every legitimate request; ordinal leaves no room for a variant.
- **`401` for a credential of another project.** The same answer as a machine that does not exist in the route's project, so
  it reveals nothing more.
- **The token endpoint is exempt.** It is anonymous, its contract is OAuth's, and it already refuses dots.

## Phases and commits

1. `docs(platform): plan the exact organization and project of the machine access check (424-241)` — this spec.
2. `fix(platform): refuse invalid organization, project and view names in API routes (424-241)` — Phase 1.
3. `fix(platform): match a machine credential's organization and project to the route (424-241)` — Phase 2.
4. `docs(platform): document the route names and the credential scope of machines (424-241)` — Phase 3.
5. `docs(platform): review the exact organization and project of the machine access check (424-241)` — the review.

## Out of scope

- The `{key}` routes of access points (`v1/access/points/{key}/…`) and keys in bodies: users only, decided by an exact role
  lookup on the key, which implies the access point exists.
- Making the stores strict (`OrganizationContainer` refusing a dot, the key/value policy store refusing an unknown project).
- The case-insensitive comparisons between a certificate and an API key inside `MachineAuthenticationMiddleware` and of the
  renewal route `{id}`: they compare two credentials, not a credential with the route.
- The legacy exemptions of organization names on creation (`CosmosAccessService.cs:988-992`, `DbCreator/src/DataSets/DataSetTarget.cs`).
