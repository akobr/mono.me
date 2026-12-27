# Choose Which Machines Get Secrets

## Overview

The review of [424-480](https://linear.app/424fun/issue/424-480/change-behavior-behind-project-settings-of-require-mtls-for-secret), which executes the whole plan of [2026-12-26 Choose Which Machines Get Secrets.md](<../2026-12-26 Choose Which Machines Get Secrets.md>). A project now has one setting, **Only these machines get secrets**, with two boxes, machines with a certificate and federated machines. Nothing is ticked by default, so a machine of a new project gets secrets as soon as its scopes allow it. A project whose machine kinds are all turned off no longer accepts API keys again, and an AI assistant can't give secrets to more machines.

The branch was reviewed by independent readers after the implementation, and their confirmed findings are fixed. They are the section "What the review changed".

## What Was Done

### 1. No fallback to a kind nobody asked for

`MachineAuthenticationPolicies.Resolve` (`Backend.Core`) answers an empty `EnabledCredentialKinds` and no `CredentialKind` when the deployment turned off every kind of the project. It falls back to the deployment's default only when the project asked for no kind at all. Creating a machine in such a project fails with a message that says why. `GET machine-authentication` is the one place where a property is now missing, and its description says so.

### 2. The contract

- `SecretDeliveryKind`, `SecretDeliveryAvailability` and `SecretDeliveryOption` in `Abstractions.Annotations`, and `SecretDeliveryKinds` and `SecretDeliveryOptions` on `KeyValuePolicy`. `RequireMtlsForSecretDelivery` is computed.
- A stored document without the new member is read by the old one, in either order of the members and with both JSON libraries.
- An unknown kind, or several kinds in one string, answers `400 InvalidSecretDelivery`.

### 3. The rules in one place

`Backend.Core/src/KeyValues/Policy/SecretDelivery.cs` has the table (`Accepts`), `Widens`, `Requested` and `Options`, as planned.

### 4. Enforcement and the reason

`GetSecretRightsAsync` (`Api.Functions/src/Security/HttpRequestDataExtensions.cs`) decides reads and writes by the setting and by what the request proved. The new reason is `federation-required` in the header `X-2S-Secrets-Withheld` and `403 FederationRequired`, with a letter of its own in the ETag.

### 5. Saving the setting

`CosmosKeyValuePolicyService.UpdateAsync` stores every value a person sends, also one that equals the default. A box is checked only when it becomes ticked, else `409 SecretDeliveryKindNotAvailable`. The key/value audit says `machines=…`, and the access audit has `SecretDeliveryKinds` next to the old member.

`IMachineAuthenticationPolicyStore` got `GetCurrentAsync`, which reads past the 60 seconds cache of an instance. The plan did not name it. The settings, the options of the boxes and the checks of an actor need what is stored now.

### 6. An AI assistant can't widen

`SetKeyValuePolicy` and `PutMachineAuthentication` refuse a request through an actor under `NoSecretReveal` that would give secrets to more machines (`403 ActorRestricted`). Both writes are bound to the policy that was compared.

### 7. OpenAPI, the SDKs and the conformance suite

The snapshot is `open.api.v0.10.82.json`, and both SDKs are generated from it. The branch had `0.10.79` until it was rebased on 424-437 and 424-438, which have documents of their own. The C# SDK has the helper `SecretDelivery` for `sform` and the MCP server. The conformance suite is version `1.2.0`.

### 8. The .NET provider, sform and the MCP server

As planned: `--secrets-for`, the warnings of `machine create` and `machine-auth`, `secretDeliveryKinds` of the MCP tool, and the texts of the reasons. Two details that the plan leaves open:

- `sform story kv policy set` ends with exit code 2 when an older API did not apply or store the choice.
- `sform account machine machine-auth` prints `none` when no kind is enabled.

### 9. The admin UI

`SecretsPolicyCard.vue` has the group with the two boxes, `SecretDeliveryDialog.vue` the question with three answers, and `SecretDeliveryHint.vue` the hint on **New machine** and on the machine's page. What differs from the plan:

- The save with the three answers is in a composable, `useMachineAuthenticationSave.ts`, so it can be tested without the page.
- The page sends the setting only when the boxes changed, not with every save. A page that is older than the API can't drop a box it does not know that way.
- **New machine** says so when the project enables no kind, and can't be sent then.
- The mock has two projects that give their secrets to federated machines only, `acme/billing` and `fabrikam/finance-cloud`.

### 10. Tests

Every project named in the plan has its tests. The automation suites follow the new setting. The ten cases of Testiny that described the old mTLS rule have their new steps (166, 188, 32 and 141 of `2SP`; 385, 442, 443, 444, 460 and 462 of `2SC`), and the snapshot `Narration/case-steps.json` was read again. The test of case 166 is now `SecretsPolicy_MoreMachines_AsksFirstAndIsKept`. The page object `SecretDeliveryDialog.cs` is ready, but no case uses it yet.

### 11. Documentation and scripts

The pages of the plan, and also `access-audit.md`, the road map, the quick start, the cookbook and the page of the admin UI, because they described the old rule. `Remove-LoadTestResources.ps1` sets no policy any more: no limit is the default, and production refuses the old command.

## What the review changed

Four readers looked for defects in the backend, the .NET clients, the admin UI, and the documentation with the acceptance criteria. Four others tried to refute what they found. The fixes were then checked once more, and CodeRabbit and Grok reviewed the pull request.

**Fixed in the API**

- An assistant's update could be compared with one version of the policy and written over the next one. A version other than the compared one is now refused (`409 PolicyVersionMismatch`).
- The check for machine kinds had the same gap. `SetAsync` takes what was compared (`MachineAuthenticationPrecondition`: the policy and the machines that get secrets), and answers `409 Conflict` when either one is another meanwhile. Without an actor's restriction the last write still wins.
- `"Certificate, Federated"` in one string was read as `Federated` alone, because the JSON converter ORs such names. `SingleNameEnumJsonConverter<TEnum>` refuses it for the machines that get secrets, the machine kinds, the scopes (it replaces `MachineScopeJsonConverter`) and the roles. The last one is older than this change: `"Reader, Contributor"` gave the role `ContributorWithSecrets`.
- A stored change could be reported as failed, because the options of the answer were read after the save. They are read before it.
- Newtonsoft lost a stored `Hsm` level, and the ticked boxes in one order of the members, when DbCreator read a policy. The lists are arrays now.
- `GET machine-authentication` reads the stored policy, so the page does not show old kinds next to new boxes.
- The store of the policy leaves out `SecretDeliveryOptions`, whoever saves it. No code saved them before, but a policy that was answered and then saved would have kept options that other settings decide.

**Fixed in the clients**

- The reason `mtls-required` told a federated machine that it had not called as one, and advised a certificate, which never helps there.
- An older API stores nothing in a project without a policy when it is asked for `true`, its own default. `sform` and the MCP server said it was saved. They now say that it was not, and fail.
- The MCP server told an assistant to make a refused change with `sform`. It now says that only the person can do it.
- The read behind a mere warning of `sform` has a limit of 5 seconds and can't fail a command that is done.

**Fixed in the admin UI**

- **Save** used the boxes as they were after the question, not as they were at the click. A box changed in between could open the secrets without a question about it.
- The question about the last kind also comes when someone else enabled that kind meanwhile. The question of the secrets card reads the enabled kinds at the click too, so it leaves out no machine that loses its secrets.
- The notice after the second save no longer says that no machine gets secrets when someone else saved the policy in between.
- A save without an answer leaves the picks of another project alone that is shown meanwhile. The form and its notice stay when only a later read of the machine policy failed.
- After a save without an answer, the page reads what is stored, and claims neither that it was saved nor that it was not.
- A Reader no longer reads that machines get secrets when their kind is not offered.
- The mock refused a machine only when it read or set the current value of a secret. It now follows the API for a version, a diff, an export, a delete, a protect, an import and a restore too, for a deleted secret, and for a reveal of any key.
- The accessibility test of the question did not check the colors in it, because axe took the dialog for hidden. It does now, and finds nothing wrong.

**Not changed, on purpose**

- The check of an assistant that enables a machine kind does not see a machine that is stored at the same moment. A person's create of a machine with a Secrets scope has passed its check, an Administrator turns its kind off, an assistant turns the kind on again, and only then the machine is stored. The machines and the policy are in two containers of Cosmos DB, so one write can't hold to both. It is no gap: the result is the same as when the person creates the machine after the assistant's change, which the person may do.
- `RequireMtlsForSecretDelivery` of a policy counts only without `SecretDeliveryKinds`, so `policy with { RequireMtlsForSecretDelivery = false }` changes nothing once kinds are chosen. No code does that; only an update sets it, and `SecretDelivery.Requested` reads that.
- A policy that the first secret of a project stored counts as saved, as the issue decides. An Administrator unticks the box there once. `key-values.md` says so.
- The onboarding text names certificates first, and the machine kinds in the settings don't mark what the deployment turned off. Both are older and belong to issues of their own.

## Verification

- .NET, all passed: Backend.Core, Api.Functions (Debug and Release), Backend.CosmosDb (the whole suite on the classic emulator before the review's fixes, and the classes they touch after them), Access.Certificates (unit and integration), Access.Federation, Access.AuthKit, Access.AzureAd, Access.Keycloak, DbCreator (unit and integration), Binding.JsonE, KeyValues.Azure.KeyVault, Sdk.NSwag, Mcp, Cli, the four Storyteller libraries, the exhibition and the playground.
- The admin UI: lint, type check, build, unit tests, the Playwright suite on the mock, and the visual suite with new screenshots.
- The TypeScript SDK: type check, lint, tests and build.
- The target-free checks of the three automation suites, and on the mock the four changed cases of the admin UI on desktop and phone.
- The deployment scripts: Pester and PSScriptAnalyzer.

Not verified:

- Nothing ran against a real deployment. Criterion 1, a new project in production whose API-key machine and federated machine get a secret by following only the documentation, was checked by reading. It needs a run after the deployment, with a `sform` packed from the repository, because the one on NuGet does not have these commands yet.
- An older API is simulated in the unit tests of the clients.
- The recordings of the six changed cases of `sform` (385, 442, 443, 444, 460 and 462 in `2SC`) are missing. They need a target whose API has the new rule and the passwords of the CLI's test users, and neither is set up yet. `Platform.Cli.Recordings` makes them once both exist. The four changed tests of the admin UI (141, 32, 166 and 188 in `2SP`) are recorded on the mock; the pull request's description has their table.

## Rollout and follow-ups

- **Deploy the API before the admin UI and the MCP server.** A rollback of the API loses the ticked boxes within a day; the runbook says what to note before it ("Rolling back the API").
- **Testiny.** The cases for the question with three answers, for a box that can't be ticked and for the hint exist (542 to 547 of `2SP`), but no test automates them yet.
- **The MCP tool `set_key_value_policy`** takes `secretDeliveryKinds` in place of `requireMtlsForSecretDelivery`. An assistant reads the parameters when it connects. A script that calls the tool with the old name has to change.
- **The branch `feat/424-274`** (public security pages, in review) describes the new rule already, so it waits for this change and its deployment.
- **424-461** (certificates in production) assumed that the strict rule is the default. It is not any more.
- **424-481** (plans) adds a further `SecretDeliveryAvailability`. The admin UI shows an unknown one with a neutral text.
