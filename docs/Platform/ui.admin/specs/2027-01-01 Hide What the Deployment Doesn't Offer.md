# Hide What the Deployment Doesn't Offer

Linear: [424-607](https://linear.app/424fun/issue/424-607/a-setting-that-hides-what-the-deployment-doesnt-offer-from-the-project) — A setting that hides what the deployment doesn't offer from the project settings.

## Problem

The admin UI lists the machine credential kinds and the secret levels that the deployment turned off. They are disabled and say "This deployment doesn't offer it." (424-458). On the hosted platform three of the five credential kinds are off. An Administrator of a project can't change that, so the page spends most of a card on options that nobody there can ever use.

The operator of a deployment needs one switch that leaves these options out. A deployment that wants to show what the platform can do keeps them.

Decided in the issue:

1. The switch is `Clients:AdminUi:ShowNotOffered`, a boolean of the API's own configuration.
2. Without it, everything is shown as today. The hosted platform turns it off.

## Current State

**What is offered** is decided by `MachineAuth:DisabledCredentialKinds`, `KeyValues:DisabledProtections` and the section `Availability` of the platform. `GET v1/access/points/{key}/features` answers a state per feature, kind and level: `Available`, `NotInPlan` or `NotOffered`. This change touches none of it.

**The configuration of the clients** (`docs/Platform/Storyteller/own-configuration.md#the-clients`):

- `Api.Functions/src/Clients/ClientsOptions.cs` has `Sform` and `AdminUi`, both of the type `ClientOptions` with three strings. `ClientsOptionsValidator` checks them, and `V1/InternalClientsHttp.cs` copies them one by one into the answer, `ClientsConfiguration` of `Abstractions.Access`.
- `InternalClientsHttp.Read()` turns an `OptionsValidationException` into a `503` until the provider has rolled the document back. A value that the binder can't convert throws an `InvalidOperationException` instead, which would be a `500`.
- `app/boot/client-configuration.ts` of the admin UI reads the member `AdminUi`, keeps only strings, and keeps the answer for five minutes in `sessionStorage`. It asks nobody when the three telemetry settings are local.
- `app/boot/telemetry.ts` (`resolveTelemetryConfig`) calls it only where telemetry may run, so never in the mock mode.
- `app/main.ts` stores the configuration in the boot state without the platform's values. The first render already waits for them, because telemetry starts before the mount.

**The places that show a state** (`src/Platform/ui.admin/src/app`):

| Place | File | Today |
| --- | --- | --- |
| Enabled credential kinds | `components/access/CredentialKindsField.vue` | every kind, disabled with the reason |
| Certificate authority | `pages/[org]/[project]/settings.vue` | always there, for every role |
| Allowed levels | `components/secrets/SecretsPolicyCard.vue`, `levelRows` | every level, disabled with the reason |
| Only these machines get secrets | the same card, `boxes` | both boxes; the state is `deliveryAvailability` of the policy, not a level state |
| Key-encryption keys | `components/secrets/SecretsKeysCard.vue` | always the rows Standard and HSM; HSM without a key says "Created when the HSM level is allowed." |
| BYOK and HYOK recipients | `components/secrets/ByokCard.vue`, `RecipientsCard.vue` | always there, with a note |
| Plan and features | `components/orgs/OrganizationPlan.vue`, `featureLines` | a line "Not offered" |

`composables/useOrganizationFeatures.ts` answers every state as `undefined` while the features load and after a failure, so an option is first enabled and then disabled.

**The automation tests.** `FeatureLimits.TurnOnAsync` (`src/Platform/UI.Admin.Automation/src/Pages`) skips a test when the text next to a control says that the deployment doesn't offer it. A control that isn't there makes it wait for its timeout and fail. Three tests expect the card Certificate authority: `SettingsMachineAuthenticationTests.CertificateAuthority_Download_SavesPem` (case 158) and two checks in `SettingsProjectTests`.

## Proposed Changes

### 1. The API: `Clients:AdminUi:ShowNotOffered`

The setting belongs to the admin UI alone, so `sform` gets no member that it ignores:

- `Abstractions.Access/src/Clients/AdminUiClientConfiguration.cs`: `public sealed record AdminUiClientConfiguration : ClientConfiguration` with `bool? ShowNotOffered`. `ClientConfiguration` is no longer sealed, and `ClientsConfiguration.AdminUi` has the new type.
- `Api.Functions/src/Clients/AdminUiClientOptions.cs`: `AdminUiClientOptions : ClientOptions` with `string? ShowNotOffered`; `ClientsOptions.AdminUi` has the new type.
- The option is a string on purpose. `ClientsOptionsValidator` takes a blank value, `true` and `false` in any case, and fails with `Clients:AdminUi:ShowNotOffered must be true or false.`, without the value, as the other rules do. So a mistake ends like every other one: it stops the start, or the document is rolled back while the endpoint answers `503`.
- `InternalClientsHttp` publishes it as a JSON boolean. A missing or blank value is left out of the answer, which means "the platform says nothing".

```json
{ "AdminUi": { "ShowNotOffered": false } }
```

The endpoint is in no OpenAPI document, so no SDK changes. An older `sform` and an older admin UI ignore the new member.

### 2. The admin UI: reading the setting

- `AppConfig.showNotOffered?: boolean`. The order is the one of every client setting: shown < the platform < local. Local is `showNotOffered` of `/app-config.json` (`true` or `false`), then `VITE_SHOW_NOT_OFFERED`. Anything else counts as missing.
- `client-configuration.ts` takes `ShowNotOffered` only when it is a boolean, and asks nobody only when all four settings are local.
- `main.ts` calls `withClientConfiguration` itself, in every mode, and stores the result in the boot state before the first render. So no page decides before the setting is known. `resolveTelemetryConfig` goes; `startTelemetry` still returns at once in the modes `e2e` and `test`.
- `boot/state.ts` gets `showsNotOffered()`, which is `true` unless the configuration says `false`.

A platform that doesn't answer within three seconds says nothing, so that page load shows everything, as today.

### 3. The admin UI: what is hidden

`useOrganizationFeatures` gets three members, the only place with the rule:

- `isHidden(state)`: the setting is off, the features are known, and the state is `NotOffered`. `NotInPlan` is never hidden.
- `hidesNotOffered`: the first two of these, for the boxes whose state comes from the policy.
- `isAwaited`: the setting is off and the features are still loading. The page waits then, so that no option appears and disappears.

When the features can't be read, nothing is hidden. Something the project uses is never hidden:

| Place | Hidden when not offered, unless |
| --- | --- |
| A credential kind | it is saved, turned off by the deployment in this project (`turnedOff`), or ticked |
| Certificate authority | a certificate kind is saved or turned off in the project; hidden only when both certificate kinds are not offered |
| A level under Allowed levels | it is switched on or stored |
| A box of Only these machines get secrets | it is ticked or stored; without any box the whole group goes, except while a limit that only a newer version knows is set |
| The HSM row of Key-encryption keys | the level is allowed or has a key |
| The card Bring your own key | BYOK is allowed or a key is saved |
| The card Recipients (HYOK) | HYOK is allowed or there is a recipient |
| A line of Plan and features | — |

The HSM row is not in the issue's table. It is a part that belongs only to HSM and would point to a switch that isn't there, so it follows the issue's sentence "together with the settings that only belong to them".

**Waiting.** While `isAwaited`, the card Machine authentication and the Secrets section show their loading state, and the Certificate authority is left out. The scroll to `#secrets` and `#machine-authentication` waits too. With the setting on, nothing waits.

**Who can tell that a project uses certificates.** The kinds of a project are readable from Contributor on, so the page reads them for that role too (the query that the card Allowed levels makes already). A Reader can't read them, so on a deployment without certificates a Reader doesn't see the Certificate authority. When the kinds can't be read, the card stays.

### 4. The mock mode

- A handler for `GET internal/v1/clients/configuration` in `app/mock/client-handlers.ts`. It answers `{}`, or `ShowNotOffered` of the mock's data.
- `window.storytellerMock.showNotOffered(show)` sets it and drops the answer that the tab kept; reload the app after the call. Together with `turnOffCredentialKinds` and `turnOffProtections` it shows both looks.
- `VITE_SHOW_NOT_OFFERED=false npm run dev:mock` starts with the options hidden.

### 5. The automation tests

- `FeatureLimits.TurnOnAsync` skips the test when the control isn't on the page while the other options of its card are: "The settings don't show it, so this deployment doesn't offer it." It decides only once the card has loaded.
- The tests that need the card Certificate authority or a box of Only these machines get secrets skip for the same reason, and the checks of `SettingsProjectTests` that list the cards accept a page without the card.
- New cases in `FeatureLimitsTests` cover it against the stand-in page.

### 6. Documentation and the hosted platform

- `own-configuration.md`: the setting, its rule, its order of sources and its local override; the README of the admin UI: the configuration table, the section on the platform's settings and the mock hooks; the public pages `admin-ui.md` and `release-notes.md`; `automation-tests.md`.
- The production runbook gets the step that turns the setting off, in the platform and not in the app settings: `main.bicep` writes the complete app settings, so a setting made by hand would be gone after the next deployment, and a value of the platform needs no deployment.

  ```powershell
  sform story config set exe.42.storyteller.system -x "Clients.AdminUi.ShowNotOffered=false" -p 42dotnet.main -v default
  ```

  The operator runs it after the API of this change is deployed. An older API ignores the member.

### 7. Tests

- .NET: the options (both values, blank, a wrong one), the answer (a boolean, absent when blank, in the entity tag, never for `Sform`), and the own configuration applied and rolled back.
- Vitest: the order of the sources; each place with both values, in use and not, `NotInPlan`, while loading and after a failure.
- Playwright on the mock: the settings of a project and the page of an organization with both values, and a kind that appears again once it is offered.

### Not part of this change

`sform`, the MCP server, the dialogs that create machines and secrets, and the promotion of a higher plan (424-481).
