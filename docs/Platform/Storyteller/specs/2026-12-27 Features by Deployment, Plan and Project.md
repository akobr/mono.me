# Features by Deployment, Plan and Project

Linear: [424-458](https://linear.app/424fun/issue/424-458/extended-organization-and-project-configuration).

Paths are in `src/Platform/Storyteller` unless noted, read at `df7b49db5`. No code is changed by this document. CodeRabbit's coding plan on the issue was used as a second opinion only.

## Problem

Every organization can use every feature that the API has. There is no way to say "this deployment doesn't offer that" while it runs, no difference between a person's own projects and a company, and no plans. The hosted platform needs all three before anybody pays for it.

The rule of the issue: **a feature works only when the deployment offers it, the organization's plan or an add-on includes it, and the project allows it.** The project's part exists (`MachineAuthenticationPolicy`, `KeyValuePolicy`). This plan adds the other two.

## Current State

- **Machine kinds.** `MachineAuth:DisabledCredentialKinds` turns kinds off in the app settings (`Backend.Core/src/Accessing/MachineAuthenticationOptions.cs:16`, rules in `MachineAuthenticationPolicies.cs`). Every consumer reads it through `IOptions<>`, so a change needs a restart. Bicep turns `Certificate` and `CertificateAndApiKey` off (`src/Platform/Deployment/main.bicep:171`).
- **The fallback to API keys** is fixed: since 424-480 a project whose kinds are all turned off accepts no machine. Step 1 of the issue's order is left with turning `ClientCredentials` off.
- **Secret levels.** No switch exists. A level without a provider answers `501 ProtectionNotConfigured`, and `KeyValuePolicy.AllowedProtections` is checked only on writes. `EnvelopeValueProtector` answers from its plaintext cache before it looks for a provider, and returns HYOK documents without any check (`Backend.Core/src/KeyValues/Protection/EnvelopeValueProtector.cs:102, 204`).
- **`304` answers.** A resolved configuration can be answered `304` from a manifest of its dependencies, without resolving anything (`Api.Functions/src/V1/ConfigurationHttp.cs:211-222`).
- **The API's own configuration** (`exe.42.storyteller.system`) takes the sections `Exhibition` and `Clients` only, polls every 150 s in production, and starts deferred: a new instance serves requests before its first read (`Api.Functions/src/OwnConfiguration/OwnConfigurationEntryPoint.cs`).
- **Organizations** are only an access point, `apt.{organization}` in `core` (`Backend.CosmosDb/src/Entities/Access/AccessPointEntity.cs`). They have no type, no creation time and no plan. `CosmosAccessService.CreateAccessPointsAsync` (`:1074`) is the only path that creates them, in one batch with the first project and the owner's account.
- **Accounts** answer `SignedUpAs` (`Business`, `Consumer`, or nothing when no agreement was accepted), computed from their agreements.
- **Clients.** `sform`, the admin UI and the MCP server show a refusal after it happened. Nothing tells them the state of a feature before.
- **Machines** carry no creation time (`MachineAccessEntity.cs`).

## Decisions of this plan

1. **What the API refuses in its first seconds.** Only what the platform could still turn off waits: a sign-in with a certificate or with client credentials, and a value of the level HSM, BYOK or HYOK. Such a request waits for the first read of the own configuration, at most until 10 seconds after the start. Then the app settings alone decide, with an error in the log. API keys, federated machines, people, public values and standard secrets never wait. A feature that must be off from the first moment belongs in the app settings.
2. **How "no plans" differs from "plans that can't be read".** An app setting says it: `Plans:Enabled`. While it is off, the deployment has no plans and nothing is looked up. While it is on, definitions that are missing or wrong are a fault, never "no plans".
3. **Statuses.** Both refusals are `409` with their own codes, `FeatureNotOffered` and `FeatureNotInPlan`. The clients show the message of a `409`, while a `501` reads as a failure of the API and a `403` as a missing role. One exception: a machine whose 60 days are over gets `403 FeatureNotInPlan` at sign-in, because its credential is right and signing in again doesn't help.
4. **A secret of a turned-off level fails the whole resolved configuration**, as an unavailable key does today. A document with a part missing would look complete to an application.
5. **When the 60 days start.** At the expiry date, or at the last change that took the feature away (the plan, the definitions, or the type of the organization). For what an organization never had, at the introduction of the plans.
6. **Which features a plan decides.** Federated machines, certificates, HSM, BYOK, HYOK, external stores and SSO. API keys and client credentials are never a matter of the plan: the table gives API keys to everybody and doesn't list client credentials.

## Proposed Changes

### 1. `ClientCredentials` off in production

`prod.bicepparam` sets `disabledCredentialKinds` to `Certificate`, `CertificateAndApiKey` and `ClientCredentials`. All three are listed, because the parameter replaces the default of `main.bicep`. AuthKit's M2M applications were never configured in production, so no machine is lost by it.

### 2. The features

`Backend.Core/src/Features/PlatformFeatures.cs`, string constants that never change: `ApiKeys`, `ClientCredentials`, `FederatedMachines`, `Certificates`, `Hsm`, `Byok`, `Hyok`, `ExternalStores`, `Sso`. It maps a machine kind and a secret level to its feature (`Certificate` and `CertificateAndApiKey` are both `Certificates`; `Public` and `Standard` have none) and lists the ones a plan decides.

`ExternalStores` and `Sso` don't exist yet. They have a place in the plans and are always "not offered".

### 3. The deployment: on or off

**App settings, the hard limit.** `MachineAuth:DisabledCredentialKinds` stays. New: `KeyValues:DisabledProtections`, only `Hsm`, `Byok` and `Hyok`; anything else stops the start. In Bicep: `disabledSecretLevels`.

**The platform, narrower only.** A new section of the API's own configuration:

```json
{
  "Availability": {
    "MachineKinds": { "ClientCredentials": false },
    "SecretLevels": { "Hyok": false }
  }
}
```

- Objects keyed by name, because arrays of a configuration merge by index and only grow by inheritance. Only `false` means something: a name that is missing or `true` follows the app settings.
- The section is read leniently and never makes the document invalid, so a mistake in it can't roll back `Clients`, and a mistake in `Clients` is not held against it. An unknown name is ignored with a warning. A value that is no boolean counts as `false`, with a warning.
- Never turned off by the section, with a warning: `Federated`, the default kind of the deployment (`MachineAuth:DefaultCredentialKind`, as in the app settings), and the kind of the API's own credential. Any of them could lock the API out of the document that turns it on again. The same for `Public` and `Standard`.
- `OwnConfigurationEntryPoint.Sections` gets `Availability`, and so does the list used outside Development without the exhibition's pins.

**One place to ask.**

```csharp
public interface IDeploymentAvailability
{
    DeploymentAvailability Current { get; }
    ValueTask<DeploymentAvailability> GetSettledAsync(CancellationToken cancellationToken = default);
}
```

`DeploymentAvailability` is an immutable snapshot: the machine options with the union of both lists as `DisabledCredentialKinds`, and the turned-off levels. `GetSettledAsync` waits as in decision 1. `AddCosmosDbAnnotations` registers one that knows the app settings only (DbCreator, tests), the API registers the one that follows the platform. It replaces `IOptions<MachineAuthenticationOptions>` in every consumer that reads the turned-off kinds: `AccessHttp`, `CosmosKeyValuePolicyService` (which copied them for the life of the process), `PolicyAwareMachineAccessService`, `SharedCertificateService`, `FederatedTokenExchangeService`, `MachineAuthenticationMiddleware` and `MachineCredentialPolicy`. The validators at the start keep reading the app settings alone.

**Off for a machine kind.** Its machines can't sign in (`401`, as today). A new machine, a reset, a shared certificate and enabling the kind answer `409 FeatureNotOffered`. Listing and deleting work.

A project keeps a kind it enabled while the deployment has it off:

- `PUT …/access/machine-authentication` replaces the policy as today, but keeps the stored kinds that are turned off now, whether the body names them or not. Otherwise the next save of any client would drop them for good. A turned-off kind that the project didn't have is `409 FeatureNotOffered`.
- The answer names them in the read-only `TurnedOffCredentialKinds`.

**Off for a secret level.**

| | |
| --- | --- |
| Refused with `409 FeatureNotOffered` | creating, changing and revealing a value, also of an old version, a diff of values, an export with secrets, an import with values, changing the level of a secret, a resolved configuration that uses one, enabling the level in the policy, checking a customer's key, rotating the key |
| Works | listing, metadata, versions without values, deleting, restoring, purging, and every other level |

- The check is the first statement of both methods of `EnvelopeValueProtector`, before the cache and before HYOK. Early checks in `CosmosKeyValueService` give the import its error per item before anything is written.
- The hourly maintenance skips a turned-off level and leaves its re-wrap open.
- **`304`.** The tag of a resolved configuration for a caller who may read secrets gets the turned-off levels (`s-Byok,Hyok` in place of `s`). While nothing is off, every tag stays as it is.
- The API's own configuration must not use a secret of these levels.

### 4. The type of an organization

- `AccessPointEntity` gets `Type` (`Personal` or `Commercial`, strings, so an older API still reads the document), `TypeChangedAt`, `CreatedAt` (the name and the type that 424-390 uses) and `PersonalAccountId`. No type means commercial. `AccessPoint.Type` is answered for an organization, never for a project.
- **One personal organization per account.** `AccountEntity.PersonalOrganization` names it. Creating one replaces the account with its ETag in the same batch, so two requests at once can't both succeed. The name counts only while that organization is still personal and carries the account's id: after a purge or a switch it frees itself. Otherwise `409 PersonalOrganizationExists` names it. Owners and members don't matter, as the issue says.
- **Creating.** `AccessPointCreate` and the body of `POST v1/access/account` get an optional `OrganizationType`. Without one, a private person gets a personal organization, everybody else a commercial one, so the onboarding and older clients work unchanged. A commercial organization for an account that signed up as `Consumer` is `409 BusinessAccountRequired`. An account that accepted no agreement counts as a business, as in the admin UI today. A type sent with a project for an existing organization must be its type, else `400`.
- **Switching to commercial.** `PUT v1/access/points/{key}/type` with `{ "Type": "Commercial" }`, for an Owner of the organization with a business account; no client app or assistant may do it for them (`ActorRestricted`). Sending it again changes nothing. `Personal` is `409 OrganizationTypeChangeRefused`: only the operator switches back.
- **The operator**: `2sInitDb organization type <organization> <type> [--account <id>]`. It checks the same rule of one personal organization, and never creates a database or seeds.
- The access audit gets `OrganizationTypeChanged`. A new organization's record names the type.
- `42` becomes a reserved name: `usg.42.storyteller` is the platform's own usage.

### 5. Plans and add-ons

**Settings** (`Plans`): `Enabled` (off by default), `IntroducedAt` (required with it), `Project` (`42dotnet.main`), `View` (`default`), `GraceDays` (60). Wrong ones stop the start. Bicep gets `plansEnabled`, `plansIntroducedAt` and `plansGraceDays`; production stays off until the definitions and the first plans are in place (the runbook lists the steps).

**The definitions** are the member `Plans` of the configuration of `rst.storyteller`:

```json
{
  "Plans": {
    "CommercialBusiness": {
      "Title": "Business",
      "OrganizationType": "Commercial",
      "Features": { "FederatedMachines": "Included", "Certificates": "Included", "Byok": "Included", "Hyok": "Included", "Hsm": "AddOn", "Sso": "AddOn", "ExternalStores": "AddOn" }
    }
  }
}
```

`IsFree` marks the one free plan of each type. Enterprise is one more plan, defined the same way. The five plans of the issue's table ship as the data set `plans` of `2sInitDb`. It is not part of `core`, which every local database gets.

**An organization's plan** is the member `Subscription` of the configuration of `usg.<organization>.storyteller`:

```json
{ "Subscription": { "Plan": "CommercialBusiness", "ExpiresAt": "2027-12-31T00:00:00Z", "AddOns": { "Hsm": { "ExpiresAt": "2027-03-01T00:00:00Z" } } } }
```

It is written with `sform story config set`, with its versions and its audit. No command of its own is needed.

- An add-on counts with any plan, so a trial of a feature is an add-on with a near expiry date.
- Without the document, after the expiry, or with a plan of the other type, the organization has the free plan of its type.
- A document that was last saved before the organization was created belongs to an earlier organization of that name and doesn't count.
- A plan name that no definition has is a mistake of the operator: it is treated like a plan that can't be read, and logged as an error.

**Reading.** The API reads both documents in process, each annotation's own content only: the effective configuration of a usage could change the definitions by inheritance, and over HTTP a machine's sign-in would wait for another sign-in. Each instance keeps them for 60 seconds. Before a refusal of something new, the plan is read again, so a plan that was just bought works at once.

**The last known plan** is kept on the access point of the organization, `Plan`: the plan's name, the features it had with their expiry dates, and the features that ended with their dates. It is written when it changes, and always before a new machine is created. If the documents can't be read, it decides. Without it, new machines and secrets follow the free plan, and existing ones keep working.

**`42dotnet`**, the organization of `Plans:Project`, has every feature the deployment offers, decided before anything is read.

### 6. When a plan doesn't include a feature

**New** needs the feature now, else `409 FeatureNotInPlan`:

- a machine of the kind, a shared certificate;
- enabling a kind or a level that the project hasn't enabled yet (an unrelated save works, turning off always works);
- a secret of the level: a new key, a deleted key written again, or a change of the level of an existing one. In an import, per item.

**Existing** goes on:

- Machines for 60 days after the feature ended, then `403 FeatureNotInPlan`. The check follows the check of the credential, so a stranger learns nothing about a plan. It is in the middleware (certificates, their renewal) and in the access check of the endpoints (federated tokens). The token exchange itself doesn't mention plans.
- Secrets without an end: they can be read, updated, rotated and restored.

API keys are never affected. The order of the refusals: deployment, plan, project.

### 7. The state of the features

`GET v1/access/points/{key}/features`, for a user with any role on the key, an organization or `organization.project`:

```json
{
  "Organization": "acme",
  "Type": "Commercial",
  "Plan": { "State": "Current", "Name": "CommercialBusiness", "Title": "Business", "ExpiresAt": "2027-12-31T00:00:00+00:00" },
  "Features": [ { "Name": "Hsm", "State": "Available", "IsAddOn": true, "ExpiresAt": "2027-03-01T00:00:00+00:00" } ],
  "MachineCredentialKinds": [ { "Name": "Federated", "State": "NotInPlan", "WorksUntil": "2027-02-25T00:00:00+00:00" } ],
  "SecretProtections": [ { "Name": "Hyok", "State": "NotOffered" } ]
}
```

- `State` of a feature: `Available`, `NotOffered` or `NotInPlan`. A level or a kind that the deployment has no provider for is `NotOffered` too.
- `State` of the plan: `None` (a deployment without plans, or `42dotnet`), `Current`, `LastKnown` or `Unknown`.
- `WorksUntil`: until when the existing machines of the kind work.
- Strings and not enums, so a later value doesn't break a released client.

### 8. Contracts and clients

- **OpenAPI and both SDKs** are generated again. `409` is documented where it was missing. The TypeScript SDK gets the constants of the codes. The conformance suite gets a vector for `409 FeatureNotOffered` on a configuration read.
- **Admin UI.** The type in the dialog for a new organization; its `409` texts by code. On the page of an organization: the type, the plan with its features, and the switch to commercial. In the settings of a project and the dialog for a new machine: kinds and levels that can't be chosen are disabled and say why, and a kind that ends says until when it works. The mock API follows the same rules. **The onboarding and the home page don't change**, as the issue asks.
- **`sform`.** `account points create` asks for the type of a new organization. `account points get` shows the type, the plan and the features. A hint for each of the two codes. No new command or option.
- **MCP.** One read-only tool, `get_organization_features`.
- **The automation suites**: tests that need client credentials become a category of their own, because production turns them off.

### 9. Tests

- `Backend.Core/test`: the snapshot and its union, the lenient section, the parsing of definitions and subscriptions, the evaluation of a plan (type, expiry, add-ons, last known, the start of the 60 days, a reused name).
- `Api.Functions/test`: the live switch end to end with the fake platform, the wait of the first seconds, both sign-in paths, the tags and the `304`, both routes, the tenant isolation, the OpenAPI document.
- `Backend.CosmosDb/test`: the type and the race of two personal organizations, the refusals of each write path, the reads that work with a level off and come back after it, the reader of the plans, the record on the access point.
- `Access.Certificates`, `Access.Federation`, `DbCreator`, `Mcp`, `Cli`, both SDKs, the conformance runners, the admin UI (unit and Playwright), `bicep build`.

### 10. Documentation

`plans.md` (new), `access.md`, `access-audit.md`, `authentication.md`, `key-values.md`, `own-configuration.md`, `data-sets.md`, `mcp.md`, `conformance.md`, the Deployment README, the cookbook, the decisions and the runbook, the public pages of the admin UI and `sform`, the release notes, `CLAUDE.md`.

## Order of work

1. This plan.
2. `ClientCredentials` off in production (1).
3. The deployment's switch (2, 3).
4. The type of an organization (4).
5. Plans, add-ons, the 60 days and the state of the features (5, 6, 7).
6. OpenAPI, SDKs, conformance (8).
7. The admin UI; `sform`, MCP and the automation suites; Bicep and the documentation (8, 10).
8. The review.

## Not included

- Certificates in production (424-461), SSO, external stores (424-348), usage counters and limits (424-334), payment, and the promotion of higher plans (424-481).
- Turning the plans on in production: a step of the operator, with a date.
- Deleting an organization (424-390). Its purge frees the personal organization and ends the plan without a change here.
- Any change of the onboarding or the home page.
