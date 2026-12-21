# The API Reads Its Own Configuration in Production

## Overview

This review covers the code part (Part 2) of [The API Reads Its Own Configuration in Production](../2026-12-21%20The%20API%20Reads%20Its%20Own%20Configuration%20in%20Production.md) (424-449), phase 2 of 424-368. The API may now read its own configuration outside Development and on Azure:

- The section `Exhibition` is taken there only while the app settings pin the organization and the owner, and the exhibition accepts those pins without a project.
- The start logs what the own configuration takes and as whom.
- `main.bicep` gains the parameters and the seven app settings of the API's Federated machine on `prod-2s-api-mi`. `prod.bicepparam` keeps it off until the operator has made the machine.
- The runbook has the operator's steps (Part 3), and the docs follow.

The same pull request trusts the claude.ai connector for writes through the MCP server, at the owner's request. That change is outside the spec.

## What Was Done

### 1. Production is allowed, with the exhibition pinned

`Api.Functions/src/OwnConfiguration/OwnConfigurationEntryPoint.cs`:

- **The refusals are gone.** The refusal outside `Development` and the refusal on a hosting platform (`DevelopmentAuthenticationGuard.FindHostingVariable`) are removed. `OwnConfiguration__Enabled` is still the only switch, and a Release build still needs a credential.
- **The pins.** `ExhibitionPins` lists `Exhibition__Organization` and `Exhibition__Owner`. `IsExhibitionPinned` also takes the `Exhibition:Organization` form, which the environment variables provider reads as well. A pin written in another case is not seen, which only leaves the exhibition out.
- **The sections.** `SectionsFor(environment, getVariable)` returns both sections in `Development`, or with both pins. Otherwise it returns `[Clients]` only, and the start goes on. `Sections` stays the full list.
- **One computation.** `Plan(environment, getVariable)` (internal) computes the key, the sections, whether the exhibition is left out, and the credential kind, which is read without throwing. `AddOwnConfiguration` uses it, and so does the start's log (section 3).
- `DevelopmentAuthenticationGuard` is unchanged: it still stops a Debug build outside Development and on the hosting platforms.
- The comments in `Program.cs` name the pins instead of "Development only".

### 2. The exhibition accepts its pins without a project

`Exhibitions/ExhibitionOptions.cs`:

- **The new state.** `IsPinned` means the organization and the owner are set and the project is not.
- **Its validity.** `IsValid` accepts this state under the same rules as the three: a valid organization name, and an owner as written. `IsConfigured` stays false, so the exhibition is not offered (`404`) until the platform names a project.
- **The message.** The validation message of `ExhibitionEntryPoint` names the pins as the allowed pair.
- **Unchanged.** Every other partial combination still stops the start. `ExhibitionHttp` already read `IOptionsMonitor` per invocation and needed no change.

### 3. A federated credential, and the start's log

New in `OwnConfiguration/`:

- **`OwnConfigurationPlan`**, the record of section 1.
- **`OwnConfigurationStartupLog`**, an `IHostedService` that `AddOwnConfigurationLog(environment)` registers only while the switch is on; `Program.cs` registers it after `AddStorytellerConfiguration()`. It logs:
  - "The API reads its own configuration {Key}, the sections {Sections}, as {Credential}." (`the actor System` without a credential);
  - why the exhibition is left out, at Information, when a pin is missing.

**Deviation: the warning covers more than an API key.** The spec warned only of an `ApiKey`. The warning now covers any kind but `Federated` outside Development, because a client secret or a token file is a secret in the app settings too. It is a warning, never a refusal, so an emergency key still works. The configuration source is added before the container exists, which is why the log is a hosted service with a plan computed again from the same variables.

### 4. The Entra application of the audience

**Deviation: no new application and no new script.** The audience already exists in production: "2S Platform Machine Federation" (`8e6538ee-d6cf-49f6-9663-efbcebd0b12f`, `scripts/New-MachineFederationApplication.ps1`, 424-419).

- **Same purpose.** It was made for exactly this: the Storyteller API as the audience of managed identity tokens, with v1 tokens, `api://<appId>` and the subject of each machine's rule picking its identity.
- **Assignments.** It already requires an assignment, and the five identities of the exhibition playground have one. A token for this audience proves nothing about any other machine, because each rule pins its subject.
- **A second application** for the same audience would only double the rules and the scripts.

So the operator's step 1 is a run of the existing script with `-IdentityName prod-2s-api-mi -ResourceGroup prod-2s-eusec-rg`, which only adds the assignment. Without it, `prod-2s-api-mi` gets no token for the audience. The help text of the script now names the API and both resource groups, with an example. There are no Pester tests: no script logic changed.

### 5. The app settings in Bicep

**`main.bicep`.**

- **The parameters:** `ownConfigurationEnabled` (`false`), `ownConfigurationAppId`, `ownConfigurationMachineId`, `ownConfigurationKey` (`@42dotnet.main.default.exe.42.storyteller.system`) and `ownConfigurationRefreshInterval`.
- **The checks:** with the switch on, both ids must be GUIDs and the key must be a full key, or the deployment fails. The new function `isGuidText` checks five groups of 8, 4, 4, 4 and 12 hexadecimal digits (after CodeRabbit's review, which found that a check of the length and the dashes let `zzzzzzzz-…` through), and the check of `mcpExchangeAppId` now uses it too.
- **Deviation: the refresh interval.** The default is `150s`, not the spec's `60s`, at the owner's request.
- **The exhibition rule is now enforced:** all three or none, or the pins alone with `ownConfigurationEnabled`. Anything else fails the deployment (`exhibitionProjectChecked`). Before this change, one or two of them were silently dropped. A part of them now fails instead, because a build of the API refuses one or two, and an older build refuses the pins too.

**`modules/functions.bicep`.**

- `exhibitionSettings` writes all three, or only the two pins while the own configuration is on.
- `ownConfigurationSettings` writes `OwnConfiguration__Enabled`, `STORYTELLER_ENDPOINT` (`https://<apiHostName>/api`), `STORYTELLER_KEY`, `STORYTELLER_CLIENT_ID`, `STORYTELLER_MANAGED_IDENTITY_RESOURCE` (`api://<app>`), `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` (the client id of the API's identity) and `STORYTELLER_REFRESH_INTERVAL` (left out while empty). It goes into the union after the exhibition.

**`parameters/prod.bicepparam`.**

- `ownConfigurationEnabled = false`, `ownConfigurationAppId` set to the federation application, `ownConfigurationMachineId = ''` and `ownConfigurationRefreshInterval = '150s'`, with a comment that points to the runbook and the rollback rule.
- Outside the spec, `mcpTrustedClientIds` now holds `https://claude.ai/oauth/mcp-oauth-client-metadata`. That client's metadata document lists only https redirects of claude.ai, and production recorded the id. The comment says why Claude Code's id is not trusted: its redirects are on loopback. The change applies at the operator's next run of `main.bicep`.

### 6. The order of the rollout

As planned:

1. the code with the switch off;
2. the switch on with all three exhibition values;
3. optionally, the project from the platform.

The rollback rule is in the runbook's "Rolling back the API", in the parameter's description and in `prod.bicepparam`: before a rollback to a build from before 424-449, set `ownConfigurationEnabled = false` with all three exhibition values.

### 7. The runbook

`docs/Platform/Deployment/runbook-azure-production.md` has a new section, "The API's own configuration", with these steps:

0. Prerequisites: the build, the document and schema, the members of `42dotnet.main`, an `sform` from the repository.
1. The identity's assignment.
2. The project's machine-auth policy, the trusted issuer and the machine.
3. The parameters, a what-if with the seven expected `+` settings, and the deployment.
4. The checks: the start log line, "Applied version …", the clients' endpoint with its header, the access audit and the exhibition. It also lists what to do when the API reads nothing.
5. The admin UI's telemetry handed over: `VITE_TELEMETRY_ORIGINS` set, the three `VITE_*` variables deleted, a redeployment.
6. Optionally, `exhibitionProject = ''`.

A "Turning it off" paragraph closes the section.

**Deviation: an extra step.** The project's machine-auth policy must allow `federated` before the machine can be created, as the exhibition runbook does for its project. The spec missed this step; the runbook's step 2 has it.

**The other docs.**

- `own-configuration.md`: the parts table, the sections with a new "The pins of the exhibition", the variables, the credentials, the trust, and "In a deployment", which lists the seven settings and the rollback rule.
- `access.md#exhibition`: the pins, the start validation, where the settings are set, and the platform's reach.
- `src/Platform/Deployment/README.md`: the parameters.
- The cookbook's note on the admin UI variables.
- `CLAUDE.md`.

### 8. Tests

`Api.Functions/test/OwnConfigurationTests.cs`:

- **Removed:** the refusals outside Development and on hosting platforms.
- **Sections and pins:**
  - in Development both sections are taken, without pins;
  - outside Development both sections are taken with both pins (`__` and `:`), and only `Clients` without them (five cases), while the source is still added;
  - the project alone is no pin;
  - on every hosting platform the switch is taken.
- **The federated settings of a deployment** make a `Federated` credential and a source without a request.
- **The start log:** its key, sections and credential; why the exhibition is left out; the warning for an API key in Production only, never with the key's value; nothing without the switch.
- **End to end in Production, pinned:** the host starts with the pinned exhibition, which passes `ValidateOnStart`. It then takes only the project of the platform's `Exhibition`, while the document's other organization and owner never apply, and it takes the clients' settings.

`ExhibitionOptionsTests`:

- the pinned state is valid and not configured, with an empty or blank project;
- pins with an invalid name or a padded owner are not valid;
- all three are not pinned;
- the host starts with the pins;
- the remaining partial states still stop the start.

**Results.** `dotnet test --project src/Platform/Storyteller/Api.Functions/test`:

| Build | Total | Passed | Skipped |
| --- | --- | --- | --- |
| Release | 4,636 | 4,635 | 1 (the Debug-only entry point test) |
| Debug | 4,636 | 4,636 | 0 |

After the reviews' fixes: Release 4,639 (4,638 passed, 1 skipped), Debug 4,639 (all passed).

**Bicep and scripts.**

- `az bicep build` and `az bicep lint` of `main.bicep` and `modules/functions.bicep`, and `az bicep build-params` of `prod.bicepparam`, pass.
- The `fail()` checks run only when ARM evaluates the template (what-if or create), so `build-params` cannot exercise them. They follow the pattern of the MCP parameters' checks, and the compiled expressions were read.
- PSScriptAnalyzer finds nothing in the changed script.

Not covered by tests: the managed identity's token in Azure. The checks in step 4 of the runbook are its test.

## After the reviews

The pull request (#271) had two reviews, one by CodeRabbit and one by Grok. Both were checked against the code; what was right was fixed.

- **The pins need the own configuration.** `AddExhibition(configuration, ownConfigurationEnabled)` has a second validation: the organization and the owner without the project stop the start while `OwnConfiguration__Enabled` is off, because nothing else would ever name the project. The message names `Exhibition:Project` and `OwnConfiguration__Enabled`, never a value. `Program.cs` passes `OwnConfigurationEntryPoint.IsEnabled(Environment.GetEnvironmentVariable)`. Bicep already refused that state (`exhibitionProjectChecked`); this covers app settings written by hand. New test: `AddExhibition_ThePinsWithoutTheOwnConfiguration_StopTheStart`; the pinned starts pass `true`.
- **The warning's name.** `HasSecretOutsideDevelopment` became `IsNotFederatedOutsideDevelopment`. It fires for every kind but `Federated`, and a certificate or a token file is no secret in the app settings. The warning now says "the credential kind {Credential}, not Federated, outside Development … without a long-lived secret".
- **The runbook.** Step 0 named the wrong step. Step 3's what-if also shows `+ Auth__TokenExchange__Actors__0__TrustedClientIds__0` when `main.bicep` has not run since the claude.ai connector was trusted.
- **Not changed.**
  - The trust of the claude.ai connector (`mcpTrustedClientIds`) stays in this pull request, as it was asked for here; the runbook names it instead.
  - The end-to-end test of the pins adds them after the platform's source, so it does not test the source's place among the environment variables. `TheSource_GoesBelowTheAppSettings_AndTheBuildDoesNotWait` already checks that order.
