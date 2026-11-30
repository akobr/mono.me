# Record the Accepted Versions of the CLA and the DPA

Linear: [424-279](https://linear.app/424fun/issue/424-279/record-which-versions-of-the-cla-and-dpa-each-account-accepted-api-and).

Line numbers refer to the tree this plan was written against (`c84ffe881`). No application code is changed by this document.

## Problem

The last step of the onboarding wizard says: "By creating an organization or joining the exhibition, you agree to the Customer License Agreement and the Data Processing Agreement." That sentence is the acceptance, but nothing records it. An account holds only its id, user name, name and access map. Without a record we can't prove which version a customer agreed to, when, or how, and we can't rely on the pricing clause (CLA 6) or on the notices of changes (CLA 13: the Owners are told at least 30 days before a change applies, and using the platform after that counts as accepting it).

What is missing:

- one place on the server that holds the current versions;
- a check that the versions a client showed are the current ones;
- a record on the account of what it accepted, when, and how;
- a way to ask the existing accounts (the owner, the testers) once;
- a record of when the Owners of each organization were told about a version;
- the record in `GET v1/access/account`, for the admin UI and support.

## Current State

### Accounts

- `Abstractions.Access/src/Model/Account.cs:5-14`: `Account { required Id, UserName, Name, AccessMap }`. It is the response of `GET v1/access/account`, `POST v1/access/account`, `POST v1/access/exhibition/join` and `POST v1/access/invitations/{id}/accept`, and the MCP tool `get_my_account` serializes it whole. About 16 test sites build `new Account { … }`, so a new member must not be `required`.
- `Backend.CosmosDb/src/Entities/Access/AccountEntity.cs:7-20`: the stored document in container `core`, partition `access`, id = the account id. Point reads use System.Text.Json, which enforces `required`; writes use the Cosmos SDK's Newtonsoft serializer (`CosmosClientProvider.cs:42-48`, nulls left out). Every user role check point-reads the account (`CosmosAccessService.GetAccountRoleAsync:104-114`), so an old document must keep reading: new members are optional and nullable (`MachineAccessEntity.Scopes`, `InvitationEntity.ValidityDays`, the rules in `ProjectSettingsEntity.cs:78-81`).
- `Backend.CosmosDb/src/AccessMappings.cs:7-13`: `ToAccount` copies the four members only.
- Writers of an account (`CosmosAccessService.cs`): `CreateAccountAsync:54-101` builds a new entity (alone, or in the batch of its access points through `CreateAccessPointsAsync:969-1100`); every other writer copies the entity it read (`entity with { AccessMap = … }`) and replaces it with `IfMatch` (`UpdateMembershipAsync:877-964`, `CreateAccessPointsAsync:1065-1073`, `Data.cs:102/107`). A new member therefore survives them. `AccessMappings.ToEntity(Account)` rebuilds from scratch but has no callers.
- Accounts are created by `POST v1/access/account` (`AccessHttp.PostAccount:87-148`), by the exhibition join (`ExhibitionHttp.EnsureAccountAsync:164-186`), by an accepted invitation (`CosmosInvitationService.EnsureAccountAsync:287-307`) and by DbCreator (`DataSetProvisioner.cs:63-77`, `Data.SeedAccountAccessAsync`, the staging owner and the 8 UI test users of `SeedAccounts.cs`).
- `IAccessService` (Backend.Core) gives newer members a default body that throws `NotSupportedException` (`GetProjectsAsync`, lines 26-27), so the nine hand-written doubles in `Api.Functions/test` keep compiling.

### The API

- `AccessHttp.PostAccount`: `EnsureUser`, the account id (`GetRegistrationAccountId`), `400` without a body when the account exists (before any other check; `TenantIsolationHttpTests.cs:166-171` pins it), the body `V1/Models/AccountCreate { Organization?, Project?, ProjectDescription? }` and its checks, the names from the token, then `CreateAccountAsync`. Its OpenAPI has no `409`.
- `ExhibitionHttp.JoinExhibition:82-114` takes no body. It finds the exhibition (`404` before any write), creates a bare account when the caller has none, and joins it as Reader, retrying a `409 Conflict` three times (`JoinAsync:205-219`). Delegated actors may join (a test pins it).
- Options follow `Exhibitions/ExhibitionEntryPoint.cs`: `AddOptions<T>().Bind(section).Validate(…, message naming the settings, never their values).ValidateOnStart()`, called from `Program.cs:129`. No unit test starts the whole host.
- `ConflictException(message, errorCode)` is mapped to `409` with its `ErrorCode` (`ErrorResponseMapping.cs:21`). Codes live in `Backend.Core/src/ErrorCodes.cs` and never change once shipped.
- Every function must be listed in `TenantRoutes.All`, classified in `OpenApiExportTests` (user-only, machine or anonymous) and, if user-only, in `OperationAccess.UserOnly`. Every non-GET function is refused for a ReadOnly actor by `ActorRestrictionMiddleware`.

### The clients

- Admin UI: the wizard (`pages/onboarding.vue`) renders the agreement line inline (lines 267-281) with links from `utils/onboarding.ts:66-70` (`agreementLinks`, no versions). `composables/useOnboardingEnd.ts` calls `createAccount(…)` (113-117) and `joinExhibition()` (81, 138). `OrganizationForm.vue:52-53` turns every `409` into "This organization already exists, or you are not its owner." The auth guard (`router/guards/auth.ts`) loads the account once per session and sends a user without one to `/invitations` or `/onboarding`. The MSW mock keeps its data in sessionStorage (`mock/db.ts:88-90`, key `2s-admin:mock-db:3`).
- `sform account register` (`Cli/src/Commands/Account/AccountRegisterCommand.cs`) checks for an account, the sign-in and the terminal (exit 43), prompts for the organization and the project, and calls `CreateAccountAsync` without any agreement.
- The MCP server never creates accounts.
- UI automation signs the pool users in through AuthKit and waits for the user menu (`UI.Admin.AutomationTests/src/Access/AuthKitSignIn.cs:26-46`).

### Configuration and documents

- Production settings belong to Bicep: `Deployment/modules/functions.bicep` writes the whole app-settings set (line 366), optional groups as `empty(…) ? {} : {…}` fragments in `union(…)` (Exhibition, 267-274), parameters in `main.bicep` and literals in `parameters/prod.bicepparam`. Locally the API reads the committed `Api.Functions/src/local.settings.json`, which Aspire uses too.
- The drafts of the CLA and the DPA (version 0.1, 30 November 2026) are on branch `chore/legal-docs` (`docs/42for.software/legal/`), published at `https://42for.software/legal/customer-license-agreement` and `…/data-processing-agreement`. Their README lists this record under "Before publishing (product)". CLA 2: an account is created by creating an organization or by joining the exhibition, and both accept the agreement.

## Proposed Changes

### Phase 1: The record in the backend

#### 1. `AgreementAcceptance` (Abstractions.Access)

New `Model/AgreementAcceptance.cs`:

```csharp
public record class AgreementAcceptance
{
    [JsonProperty(Required = Required.Always)] public required string CustomerLicenseVersion { get; init; }
    [JsonProperty(Required = Required.Always)] public required string DataProcessingVersion { get; init; }
    [JsonProperty(Required = Required.Always)] public required DateTimeOffset AcceptedAt { get; init; }
    // Organization, Exhibition or SignIn (AgreementAcceptancePaths).
    [JsonProperty(Required = Required.Always)] public required string Path { get; init; }
}
```

`AgreementAcceptancePaths` holds the three values: `Organization` (`POST v1/access/account`, with or without an organization: the value names the route), `Exhibition` (the join that created the account) and `SignIn` (the one-time question of the admin UI). The path is a string, not an enum: an older API that meets a value it doesn't know must still read the account, which every role check reads. The Newtonsoft attributes only give the OpenAPI document its `required` list.

`Account` gets `public IReadOnlyList<AgreementAcceptance> Agreements { get; init; } = [];`, oldest first. Not `required`, so the existing `new Account { … }` sites compile.

#### 2. The stored record (Backend.CosmosDb)

- `AccountEntity.Agreements`: `List<AgreementAcceptanceEntity>? Agreements { get; init; }`, not required; an account stored before reads as `null`, and `null` is not written.
- `AgreementAcceptanceEntity`: the four members, every one optional (`string?`, `DateTimeOffset?`), as `ProjectSettingsEntity` does.
- `AccessMappings.ToAccount` maps the list (an entry without both versions is left out; `null` becomes `[]`). The unused `ToEntity(Account)` is removed, so nothing can rebuild an account without its record.

#### 3. Creating an account with its acceptance

- Backend.Core `Accessing/Model/AgreementAcceptanceCreate`: `required CustomerLicenseVersion`, `required DataProcessingVersion`, `required Path`, and `DateOnly? CustomerLicenseEffectiveFrom`, `DateOnly? DataProcessingEffectiveFrom` (the configured dates, kept with the notices of § 5).
- `AccountCreate.Agreement` (`AgreementAcceptanceCreate?`, default `null`).
- `CosmosAccessService` takes a trailing `TimeProvider? timeProvider = null` (`?? TimeProvider.System`, as `CosmosInvitationService`). `CreateAccountAsync` stores `Agreements = [entry]` with `AcceptedAt` from the clock, in the same single write or batch as today. No extra write, no change of the batch shapes.

The service trusts the versions it gets: the API checks them (§ 9) before it calls it. Invitations and DbCreator pass no acceptance; their accounts are asked once (§ 16).

#### 4. `IAccessService.AcceptAgreementsAsync`

```csharp
// Records the acceptance of an existing account and tells the Owners (§ 5). Idempotent: an account that already
// accepted these versions is returned as it is. NotFoundException when the account doesn't exist.
Task<Account> AcceptAgreementsAsync(string accountId, AgreementAcceptanceCreate acceptance, AccessCaller caller)
    => throw new NotSupportedException("This access service does not support agreements.");
```

`CosmosAccessService`:

1. Reads the account with its ETag; `NotFoundException` when it is missing.
2. When an entry has the same two versions, returns the account without a write.
3. Writes the notices of § 5 for every organization the account owns.
4. Replaces the account (`entity with { Agreements = [.. old, new] }`, `IfMatch`); after a `412` it starts again at 1, once, then throws `ConflictException(…, ErrorCodes.Conflict)`.

The notices come first: they are idempotent, so a failed replace leaves notices that a retry finds, and a notice never misses an acceptance.

#### 5. Notices to the Owners (`AgreementNoticeEntity`)

A new document in container `core`, partition `access`, one per organization, Owner and pair of versions:

| Member | Value |
| --- | --- |
| `id` | `agn.{organization}.{hash}`, the hash a SHA-256 (hex) of the account id and both versions, so the id is deterministic and safe for any account id |
| `Organization` (required) | the organization's key |
| `AccountId` | the Owner who was told |
| `CustomerLicenseVersion`, `DataProcessingVersion` | the versions |
| `NotifiedAt` | the server time |
| `CustomerLicenseEffectiveFrom`, `DataProcessingEffectiveFrom` | the configured dates (`yyyy-MM-dd`), when set |

`AcceptAgreementsAsync` creates one for each key of the account's `AccessMap` without a dot whose role is `Owner`, and ignores a `409` (the first time told stays). Nothing computes an "applies from" date: the notice keeps the time it was told and the configured dates, and the CLA decides. The notices are written only by the sign-in path: an account that creates an organization accepted the current versions with it, which its own record shows. No route reads them; support reads the documents. `EntityOrganizationTests` and `InterceptedBatch.IdOf` learn the new type.

#### 6. Tests of phase 1

- `Backend.CosmosDb/test` (emulator, `STORYTELLER_TESTS_USE_CONTAINER=true`): creation with and without an organization stores the acceptance with the clock's time and the path; an account written without `Agreements` reads with `[]`; membership changes, a second project and the exhibition join keep the record; `AcceptAgreementsAsync` appends once, is idempotent, writes one notice per owned organization (none for a project or a lower role), keeps the first notice, retries after a concurrent change (`ReplaceInterceptor`), and refuses a missing account.
- A serialization test next to `AuditActorSerializationTests`: an old document reads, `null` is not written.

### Phase 2: The API

#### 7. Settings (`Legal`)

`Api.Functions/src/Agreements/AgreementsOptions.cs`, section `Legal`, registered by `AddAgreements(services, configuration)` from `Program.cs` next to `AddExhibition`, with `ValidateOnStart`:

| Setting | Meaning |
| --- | --- |
| `Legal:CustomerLicenseVersion` | the current version of the CLA, e.g. `0.1` |
| `Legal:CustomerLicenseUrl` | where the clients link it |
| `Legal:CustomerLicenseEffectiveFrom` | optional, `yyyy-MM-dd`: from when this version applies |
| `Legal:DataProcessingVersion`, `Legal:DataProcessingUrl`, `Legal:DataProcessingEffectiveFrom` | the same for the DPA |

- **All four or none.** The two versions and the two URLs are set together, or the deployment asks for no agreements (a self-hosted deployment has no 42for.software agreements): nothing is checked, recorded or asked. An effective date without them, a version outside `[0-9A-Za-z][0-9A-Za-z._-]{0,31}`, a URL that is not absolute `https` (or `http` on `localhost`) or a date that is not `yyyy-MM-dd` stops the start with a message that names the settings, never their values.
- **Compared as written.** A version is current when it equals the setting (ordinal). There is no order of versions: anything else is outdated.
- The options are only the API's: DbCreator and the test fixtures need nothing.

#### 8. Models

- `V1/Models/AgreementVersions { string? CustomerLicenseVersion; string? DataProcessingVersion }`: the body of the acceptance and of the join.
- `V1/Models/AccountCreate` gets the same two members.
- `V1/Models/CurrentAgreements { required AgreementDocument CustomerLicense; required AgreementDocument DataProcessing }` and `AgreementDocument { required string Version; required string Url; string? EffectiveFrom }` (`yyyy-MM-dd`), both with `Required.Always` on the required members.

#### 9. The check and its error

`ErrorCodes.AgreementVersionsOutdated` (`409`). A request whose versions are missing or not current gets `ConflictException("The agreements changed, or the request did not name them. The current ones are the Customer License Agreement {v} and the Data Processing Agreement {v}: review them (GET v1/access/agreements) and send their versions.", ErrorCodes.AgreementVersionsOutdated)`. The message names the current versions, so an older client prints something useful. The code differs from `Conflict`, so the join's retry never retries it and the clients tell it from an existing organization.

#### 10. `GET v1/access/agreements` (`GetAgreements`)

User-only (`EnsureUser`; works before the account exists, as `GET v1/access/exhibition`). `200 CurrentAgreements`, `404` without a body when the deployment asks for none, `Cache-Control: no-store`. Options are read per request.

#### 11. `POST v1/access/account/agreements` (`AcceptAgreements`)

User-only, body `AgreementVersions` (`RequestBodyLimits.Control`). Order: `EnsureUser`; a delegated actor gets `403 ActorRestricted` ("Only the person accepts the agreements, not a client that acts for them."; a ReadOnly actor is already refused by the middleware); `404` with an `ErrorResponse` when the deployment asks for none; `400` without a body; the check of § 9; `AcceptAgreementsAsync(GetIdentityUniqueId(), … Path = SignIn, the configured dates …)`; `200 Account`. `404` when the account doesn't exist.

#### 12. `POST v1/access/account`

After the existing checks (the existing account still gets its bodyless `400` first) and before the names are read: with agreements configured, the check of § 9, then `Agreement = { versions, Path = Organization, dates }`. The `409` (`AgreementVersionsOutdated`, and the existing `AccountExists` of a concurrent create) is documented with an `ErrorResponse` body.

#### 13. `POST v1/access/exhibition/join`

Takes an optional `AgreementVersions` body (a malformed one is `400`). The versions count only when the join creates the account: with agreements configured, the check of § 9 runs before the create (outside the catch of `EnsureAccountAsync`, so a concurrent create can't swallow it) and the account is created with `Path = Exhibition`. A caller who has an account joins as today, whatever the body says: it accepts nothing. The `409` description names both codes.

#### 14. The tables and tests of the API

- `Definitions` (routes `v1/access/agreements` and `v1/access/account/agreements`, operation ids), `OperationAccess.UserOnly`, `OpenApiExportTests` (`UserOnlyOperations`, the exhibition operation now has an optional body and a `400`, `CreateAccount` a `409`, the request-body table, the new schemas), `TenantRoutes` (`Other(…, TenantGate.Caller)` for `GetAgreements`; `AcceptAgreements` acts on the caller's own account), the route tests.
- `AgreementsOptionsTests` (binding, all four or none, the formats, messages without values), `AgreementsHttpTests` (both routes: configured or not, machines, delegated actors, missing body, outdated versions, `no-store`, the service call), `MembersHttpTests` (versions passed with path `Organization`, missing or outdated versions give `409` without a create, `{}` with current versions creates a bare account, unconfigured deployments unchanged), `ExhibitionHttpTests` (a new account needs current versions, an existing one doesn't, the order of calls).

#### 15. Deployment and local settings

- `local.settings.json`: `Legal:*` with version `0.1` and the two 42for.software URLs, so local and Aspire runs exercise the feature.
- Bicep: `main.bicep` parameters `legalCustomerLicenseVersion`, `legalCustomerLicenseUrl`, `legalCustomerLicenseEffectiveFrom`, `legalDataProcessingVersion`, `legalDataProcessingUrl`, `legalDataProcessingEffectiveFrom` (default `''`), passed to `modules/functions.bicep`, which writes `Legal__*` as one all-or-none fragment plus the two optional dates; `prod.bicepparam` sets `0.1` and the two URLs, the versions the wizard already shows. The deployment README, the cookbook (8.3) and the runbook (a section "Publishing a new version of an agreement": publish the document, then change the parameters; existing accounts are asked at their next sign-in) follow.

### Phase 3: The SDKs

#### 16. Regeneration

Export the new document with `OpenApiExportTests` (`STORYTELLER_OPENAPI_EXPORT`), add it to `Sdk.NSwag/` (keeping the old ones) and replace the one in `sdk.typescript/`, run NSwag 14.6.3 (`Sdk.NSwag/README.md`) and `npm run generate`, and update the file names in both READMEs. Both new operations sit under the Access tag, so no new client class is needed. The generated join becomes `joinExhibition(agreementVersions?, options?)` and `JoinExhibitionAsync(body = null, …)`; existing calls compile.

### Phase 4: The clients

#### 17. The admin UI

- `utils/agreements.ts`: the labels of the two documents, the texts of the question and the account card, and a `versionsOf(current)` helper. `agreementLinks` leaves `onboarding.ts`; the links come from the API.
- Session store: `agreements` (`CurrentAgreements | null`), `agreementsStatus` (`unknown`, `loading`, `ready`, `none` after a 404, `error`), `loadAgreements(force)`, and `agreementsDue`: the account is ready, the deployment has agreements, and no entry of `account.Agreements` has both current versions. Sign-out clears them.
- Auth guard: a signed-in user loads the account and the agreements together, once per session; a failed load of the agreements asks nothing this session.
- `components/shell/AgreementsDialog.vue`, mounted in `DefaultLayout`: a `UModal` that can't be dismissed, open while `agreementsDue`. It names both documents with their links and versions and, when set and in the future, the date they apply from. Its title tells a first acceptance ("Accept the agreements") from a change ("Our agreements changed"). "Accept and continue" calls `acceptAgreements` with the versions shown and puts the returned account in the session; on `AgreementVersionsOutdated` it reloads the agreements and says so; "Sign out" signs out. Because the guard loads both before the first render, the dialog renders together with the user menu.
- Wizard: the agreement line keeps its text and takes its links from the session's agreements; it is hidden when the deployment has none, and a failed load shows a warning with Retry and holds both ways to end. `useOnboardingEnd` sends the versions with `createAccount` and with `joinExhibition`. On `AgreementVersionsOutdated` it reloads the agreements, keeps the form, and shows "The agreements changed since you opened this page. Review them, then try again." It never rethrows that error to `OrganizationForm`.
- Account page: a card "Agreements" with every acceptance, newest first: the two versions, the time and how ("when you created your organization", "when you joined the exhibition", "when you signed in"); "You haven't accepted the agreements yet." when the deployment has some and the account none.
- Mock: the current agreements (`0.1`, the same URLs) in the mock db, the seeded accounts accepted them, `GET /access/agreements`, `POST /access/account/agreements`, the check in `POST /access/account` and in the join that creates an account; `window.storytellerMock.setAgreements(customerLicense, dataProcessing)` to publish new versions and `forgetAgreements()` to empty the account's record (mirrored in `test/e2e/support.ts`, the C# `MockApi` and the README); the storage key moves to `…:4`.
- Tests: unit tests of the store, the guard, the dialog, the wizard (versions sent, outdated versions keep the form, the line from the API), the account card and the mock; e2e: the versions in the bodies of the wizard, the dialog after `setAgreements`. The visual baselines don't change: the line keeps its text and the seeded accounts are never asked.

#### 18. UI automation

`AuthKitSignIn`: after the user menu shows, when the agreements dialog is open, it accepts it. That is the one-time question of the pool users of a deployed target, once per version. The automation docs say so. The onboarding constants stay.

#### 19. `sform account register`

After the terminal check, `GetAgreementsAsync` (a `404` means none), then "By creating the account, you accept the Customer License Agreement 0.1 (url) and the Data Processing Agreement 0.1 (url)." before the prompts, and the versions in `AccountCreate`. On `409 AgreementVersionsOutdated` it reloads, prints the new versions and links, and asks to run the command again (exit 2). No new option. The unit tests (`AccountDefaultProjectWritersTests`) and the automation script of SGN-OUT-04 follow; no output may contain "account register".

#### 20. Documentation

- `docs/Platform/Storyteller/access.md`: a section "Agreements" (the settings, the record and its paths, the check and its error, both routes, the one-time question, the notices, the limits), the routes in "Accounts", the join's body in "Exhibition", the error code row.
- `docs/Platform/development.md` (the local `Legal` settings), `docs/42for.net/platform/admin-ui.md` (the line, the dialog, the account card), `docs/42for.net/cli/sform.md` (registration), the admin UI README (the mock hooks), `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, `src/Platform/Deployment/README.md`, the cookbook and the runbook, and the Storyteller line of `CLAUDE.md`.

## Decisions

- **One record on the account, append-only.** It is what `GET v1/access/account` returns and what the admin UI decides on. A change of the documents adds an entry; nothing is removed. It stays small: one entry per version an account accepted.
- **Missing versions are outdated versions.** The acceptance criteria want every new account of the two routes to carry its versions, so an older client (sform, a cached admin UI) is refused with a message that names the current versions, not let through without a record.
- **The deployment decides whether there are agreements.** Without the four settings nothing changes: self-hosted deployments have their own terms, and the tests and DbCreator need no settings.
- **The links come from the API too.** The versions and their documents change together; the admin UI and sform show what the API checks.
- **The join checks versions only when it creates the account.** An existing account accepts nothing by joining.
- **Invited and seeded accounts are asked once**, like the existing ones. The invitation route keeps its contract, and the record never claims an acceptance that didn't happen.
- **The question is a dialog, not a page.** It needs no reserved organization name, keeps the deep link and the shell, and the automation sees it with the user menu. Only the admin UI asks; the API refuses nothing to an account that hasn't accepted, so sform, machines and the MCP server keep working.
- **A delegated actor can't accept** for the person (the MCP server, any token exchange).
- **Owners are told through the same question.** Without an email service, the question is the notice; the notice records keep who was told, when, and the dates the versions apply from.

## Phases and commits

1. `docs(platform): plan the record of the accepted versions of the CLA and the DPA (424-279)`
2. `feat(platform): record the accepted agreements on the account (424-279)`: phase 1.
3. `feat(platform): check and record the agreements in the API (424-279)`: phase 2.
4. `chore(platform): regenerate the SDKs for the agreements (424-279)`: phase 3.
5. `feat(platform): show, send and ask the agreements in the admin UI and sform (424-279)`: phase 4 (may split into the admin UI and sform).
6. `docs(platform): review the record of the accepted agreements (424-279)`.

## Out of scope

- Email to the Owners (the legal README's "A way to email the Owners of every organization").
- Business or private person, and a CLA without the DPA (424-357); the record leaves room for it.
- A checkbox in place of the line (a question for the lawyer, 424-273).
- Publishing the documents at their URLs (424-331), and the checklist of the legal README (branch `chore/legal-docs`).
- Refusing API calls of accounts that haven't accepted; a question in sform or the MCP server.
- A route that reads the notices; new Testiny cases for the dialog.
