# Features by Deployment, Plan and Project

## Overview

The review of [424-458](https://linear.app/424fun/issue/424-458/extended-organization-and-project-configuration), which executes the whole plan of [2026-12-27 Features by Deployment, Plan and Project.md](<../2026-12-27 Features by Deployment, Plan and Project.md>). A feature now works only when the deployment offers it, the plan of the organization or an add-on includes it, and the project allows it. An organization is personal or commercial, the operator gives it a plan in the configuration of `42dotnet.main`, and every client can read which features work and why the others don't.

Nothing changes in production by the deployment alone, except that machines can't get client credentials there any more. The plans are off until the operator turns them on with a date.

The branch was reviewed by independent readers during the implementation, and their confirmed findings are fixed. They are the section "What the review changed".

The branch was rebased on 2026-12-28 onto the deletion of organizations, projects and views (424-390). What that changed, and what the second look at the reviews of the pull request found, is in [2026-12-28 Rebase onto Main and Reviews of Features by Deployment, Plan and Project.md](<2026-12-28 Rebase onto Main and Reviews of Features by Deployment, Plan and Project.md>).

## What Was Done

### 1. Client credentials off in production

`prod.bicepparam` turns off `ClientCredentials` next to the two certificate kinds, as planned.

### 2. The features

`Backend.Core/src/Features/PlatformFeatures.cs` names the nine features, and maps a machine kind and a secret level to its feature. `ExternalStores` and `Sso` are in the plans and always answer `NotOffered`.

### 3. The deployment: on or off

- `IDeploymentAvailability` (`Backend.Core`) is the one place that says what the deployment offers. `PlatformAvailability` (`Api.Functions/src/Features`) joins the app settings with the section `Availability` of the API's own configuration, within one poll and without a restart.
- **The wait of a new instance** differs from the plan. In place of `GetSettledAsync` there is `GetForAsync` with the machine kind or the secret level that is asked about, so a request waits for the first read only when the platform could have turned off what it asks for.
- `AvailabilitySection` reads the section leniently, as planned, and also reports a group that it doesn't know.
- `KeyValues:DisabledProtections` stops the start when it names anything but `Hsm`, `Byok` or `Hyok`. A typo in `MachineAuth:DisabledCredentialKinds` stops the start now too (`EnumListValidator`).
- The refusals of the machine kinds and the secret levels, the policy of a project that keeps its turned-off kinds (`TurnedOffCredentialKinds`) and the tags of the resolved configurations are as planned.

### 4. The type of an organization

- `AccessPoint.Type`, `OrganizationType` in the two bodies that create an organization, `PUT v1/access/points/{key}/type` and `2sInitDb organization type`, as planned. One account has one personal organization, which a batch with the ETag of the account guards.
- An unknown type answers `400 InvalidOrganizationType`, a code the plan doesn't name.
- The operator's switch to commercial doesn't ask for a business account, because it is the operator's decision. `--account` is taken only with `Personal`.

### 5. Plans and add-ons

- `PlanCatalog`, `PlanSubscription` and `PlanEvaluation` read the definitions and the plan of an organization and decide. `OrganizationPlans` keeps them for 60 seconds, and reads the plan again before it refuses something new. `CosmosOrganizationPlanSource` reads both documents in process.
- The last known plan is on the access point of the organization, as planned, and is written before a new machine is created.
- The five plans of the issue are the data set `plans` of `2sInitDb`. A second seed never overwrites a definition that the operator changed.
- Before `Plans:IntroducedAt`, no plan decides anything. The plan leaves this open.

### 6. When a plan doesn't include a feature

As planned: `409 FeatureNotInPlan` for something new, and `403 FeatureNotInPlan` for a machine 60 days after its feature ended. A renewal of a machine's certificate documents the `403` too. An import names the refused secrets in its `400 ImportInvalid`, each with its own code.

### 7. The state of the features

`GET v1/access/points/{key}/features` (`OrganizationFeatureStates`, `OrganizationsHttp`), as planned.

### 8. Contracts and clients

- **OpenAPI, the SDKs and the conformance suite.** The snapshot is `open.api.v0.10.110.json`, and both SDKs are generated from it. The conformance suite is version `1.4.0`, with a vector for each of the two codes.
- **`sform`** asks for the type of a new organization at a prompt, and shows the type, the plan and the features in `account points get`. No new command or option.
- **The MCP server** has the read-only tool `get_organization_features`, and a hint for each code.
- **The admin UI.**
  - **New organization** asks for the type, and a private person can pick only **Personal**. The page of an organization shows its type, its plan and its features, and an Owner of a personal one gets **Switch to commercial**.
  - In a project, a machine kind or a secret level that can't be used is disabled and says why: in the settings, in **New machine** and in the Values store. A kind or level that the project has already stays, and can be turned off.
  - A notice at the machines says until when they work after their kind left the plan.
  - The features only explain what the API decides. When they can't be read, the UI disables nothing and the API still refuses.
  - The form of the onboarding now refuses the organization name `42` too, as the API does. No text of the onboarding or of the home page changed.
- **Bicep.** `disabledSecretLevels`, `plansEnabled`, `plansIntroducedAt` and `plansGraceDays`. The runbook has the steps that turn the plans on.
- **The automation suites.**
  - The page objects skip a test, with the reason, when it needs a kind or a level that the project can't have (`FeatureLimits`). Any other refusal still fails it.
  - The CLI suite has the category `ClientCredentialsKind` next to `CertificateKinds`, so a run against production can leave both out.
  - A test that creates an organization picks **Commercial**, because an account has only one personal organization.

### 9. Tests

As planned, in each project that the plan names, and in these places too:

- `Libraries/Platform/Storyteller/Configuration/test`: a rejected document, its rollback, and a new document that arrives during the rollback.
- `ChromiumChecks` of the admin suite: `FeatureLimitsTests`, against a stand-in page.
- The mock of the admin UI answers the refusals in the order of the API, and its own unit tests check that.

### 10. Documentation

`plans.md` is new. The pages of the plan are updated, and also `inheritance.md`, for the tags of the resolved reads. The release notes have the change as a group of 0.1.0. `key-values.md` said a wrong time for the revocation of a customer's key and is corrected.

## What the review changed

Independent readers looked for defects in each part, and others tried to refute what they found.

**Fixed in the API**

- A mistake in another section of the API's own configuration takes the whole document back, and so turned a feature on again that `Availability` had turned off. The configuration provider now says that it took a document back (`StorytellerConfigurationStatus.IsRolledBack`), and the availability keeps what it knew.
- The policy of machine authentication, and a new machine without a named kind, decided before the first read of a new instance. They wait now too.
- The 60 days could start too late, or never, for an organization without a last known plan. They count from the last change that may have ended the feature: the plan, the type or the document.
- A plan that is over, or that belongs to an earlier organization of the same name, no longer needs a definition. Before, a removed definition made the plan unreadable.
- The answer about the features could name a plan of the other type just after a switch.
- An organization that can't be read keeps what is known of it, and nothing is written over it.
- The daily check of the customers' keys forgot a new key version while another level was being re-wrapped.
- Enabling two secret levels at once could store the first and refuse the second. All levels are asked about before the first change.
- `2sInitDb seed` reports a second personal organization as wrong input, not as a crash.
- After a rejected document, the return to the previous one raised no reload, so the availability kept a feature off. It raises one now, also when a new document arrives while the rejected one is being taken back.
- The record of the last known plan says whether the operator assigned anything (`IsAssigned`). So a feature that left the free plan ends with that change, and not when the API notices it.
- A slow failure of reading a plan is kept for its 10 seconds from the end of the read, so the next request doesn't wait again.
- The operator's type command puts the name of a personal organization back on its account, and names the other organization when there is one already.

**Fixed in the clients and the operations**

- `sform` lists the refused items of an import, each with its message.
- A day that doesn't exist in `plansIntroducedAt` stops the deployment of `main.bicep`.
- The runbook names what a rollback to an older build loses, such as the types of the organizations, and how to put it back.
- The admin UI claims nothing when the switch to commercial gets no answer, and warns instead. The confirmation says that the free commercial plan can include less.
- An import in the admin UI lets a secret whose level left the plan get a new value. **Check** and **Import** list each refused key with its reason.
- The reasons of disabled kinds and levels, a refusal in **New organization** and the end of the switch reach a screen reader.
- The mock of the admin UI refuses an import and a changed policy in the order of the API.

**Fixed after the review of the pull request (CodeRabbit)**

- A new machine with a feature of the plan could be created before the last known plan was recorded, when another request read the plan again in between. The answer and whether it is recorded now come from the same read.
- The end of a plan is an end like the one of a feature, also when the plan has no definition: the plan is read again when it is reached, and the free plan that follows is recorded before a new machine.
- A policy that keeps a kind without asking the plan, because the project has it already, is stored only while the project still has it. Before, a save could bring back a kind that was turned off meanwhile and isn't in the plan.
- A save keeps a kind that was turned off when the client read the policy, also when the deployment offers it again since. The client sends it back in `TurnedOffCredentialKinds`, as the admin UI does now, so it can't bring back a kind that somebody else took out meanwhile. `sform` and the MCP server replace the kinds with the ones they are given, and keep only what is turned off at that moment.
- A secret level that is turned on or off during a resolve leaves no manifest, so no `304` can answer for the wrong state.
- The admin UI counts such a kind when it warns that the secrets of the project lose their last kind of machine.
- The mock of the admin UI lets no plan decide before the plans are introduced, and keeps the ends of a last known plan.
- The dialog **New machine** of the automated tests skips a test whose preselected kind can't be used, and fails or skips at once when the API refuses the machine.
- The test of the data set `plans` makes the operator's change that its name promises, and the tests of the days in the admin UI pass in every time zone.
- The documents say when a call of an existing machine asks the plan (last), what a rollback without the operator can miss, and that a last known plan keeps its ends.

**Not changed, on purpose**

- Protecting several secrets at once is refused as a whole when the level isn't in the plan, also when some of them have it already. The policy of the project decides in the same way.
- A project whose default kind is turned off gets another default with its next saved policy. The answer names that default, so the save stores what the Administrator saw.

- Several requests that need the plan of one organization at the same moment each read it. The reads are two point reads, and the result is the same.
- A policy has one place for an open re-wrap, and a rotation by hand overwrites it. This is older than this change. While a level is off, its open re-wrap also holds back the one of another level.
- While the documents of the plans can't be read, the last known plan can be of the other type for an organization that has just switched.
- A plan that the operator assigns and deletes between two looks of the API leaves no trace, so the 60 days can start too early. `plans.md` says to end a plan with `config edit` instead.
- In the admin UI, **Rotate now** of an HSM key and **Add trusted issuer** stay enabled when the level or the kind can't be used. The API refuses what it must, and the UI shows the answer.

## Verification

- .NET, all passed: every unit test project of Storyteller (Api.Functions in Debug and Release), Cli, Automation.Shared, the libraries under `src/Libraries/Platform/Storyteller`, the exhibition and the playground.
- The Cosmos DB suites on the vNext emulator in GitHub Actions, all passed: Backend.CosmosDb, Access.Certificates, Access.Certificates.Azure.KeyVault and DbCreator.
- The TypeScript SDK: type check, lint, tests and build.
- The admin UI: lint, type check, build, unit tests and the Playwright suite on the mock, on desktop and phone.
- The target-free checks of the three automation suites, and on the mock the admin suite's tests of Settings, Projects, Access and the Values store.
- `bicep build` of the four entry points.

Not verified:

- **Nothing ran against a real API or a deployment.** The switch in the running deployment was tested with a fake platform, and the runbook's steps were checked by reading.
- The tests that need the classic Cosmos DB emulator didn't finish as a whole suite, because that emulator crashed under it. The pull request runs only the ones that need it.
- Docker didn't answer on the machine of the implementation. So the integration tests of KeyValues.Azure.KeyVault ran only after the rebase, on 2026-12-28, and passed. The changed automated tests of the admin UI (TC-157, TC-179 and TC-186 in `2SP`) were recorded later, on 2026-12-28 from `6f31dac` (after the rebase `528c73a76`): all three passed and are published to their cases. Their QA reviews left three gaps in TC-157 and one in TC-186 (the table and the gaps are in the description of the pull request). The 19 tests that only use changed page objects are not recorded yet; the pipeline `Platform.UI.Admin.Recordings` records them after the merge.
- No automated test of the two suites that run against a deployment covers the type, the plan and the switch to commercial yet.

## Rollout and follow-ups

- **Deploy the API before the admin UI and the MCP server.** An older API knows no type, plan or features. The admin UI then restricts nothing and the API decides, but nothing explains a refusal.
- **The schema of the operator's project.** The section `Availability` is a new part of the configuration `exe.42.storyteller.system`. If production has a schema for it that refuses unknown members, add the section there first.
- **Turning the plans on** is a step of its own: the runbook, "Turning the plans on". It needs the definitions, a plan for each organization that uses more than the free one, and a day.
- **Testiny.** Cases 8 and 496 of `2SP` should pick **Commercial** for a new organization, and case 215 needs a note that it is skipped where HSM can't be used. Case 307 of `2SC` could use a federated machine in place of a certificate one, and would then run in production.
- **`sform` drops the server's message of a `401`**, so a machine of a turned-off kind sees only that the sign-in failed. This is older than this change.
- **One place for an open re-wrap** per policy, and a rotation by hand overwrites it (see above).
- **424-461** (certificates in production) turns the certificate kinds on by taking them out of `disabledCredentialKinds`. **424-334** (counters and limits), **424-348** (external stores) and **424-481** (promotion) build on the plans.
