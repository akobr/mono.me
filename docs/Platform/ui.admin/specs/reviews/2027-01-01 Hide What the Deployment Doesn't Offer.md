# Hide What the Deployment Doesn't Offer

## Overview

This review covers [424-607](https://linear.app/424fun/issue/424-607/a-setting-that-hides-what-the-deployment-doesnt-offer-from-the-project). The API has the setting `Clients:AdminUi:ShowNotOffered`. With `false`, the admin UI leaves out the credential kinds, secret levels and organization features that the deployment doesn't offer, and the settings that only belong to them. Without the setting everything is shown as before. The change was delivered in one phase, as planned in [the spec](../2027-01-01%20Hide%20What%20the%20Deployment%20Doesn%27t%20Offer.md). Section 8 has what a review of the change corrected, and section 9 where the result differs from the spec.

**The hosted platform still shows everything.** The operator turns the setting off after the deployment (section 6).

## What Was Done

1. **The API.** `AdminUiClientConfiguration` and `AdminUiClientOptions` add `ShowNotOffered` for the admin UI only; `sform` never gets it. `ClientsOptionsValidator` accepts a blank value, `true` and `false`, and refuses anything else without repeating it. `InternalClientsHttp` publishes the setting as a JSON boolean and leaves it out of the answer when it is missing or blank. To keep the two clients apart, `Publish` became `PublishSform` and `PublishAdminUi`.

2. **Reading the setting.** `AppConfig.showNotOffered` comes from `/app-config.json`, then `VITE_SHOW_NOT_OFFERED`, then the platform. `main.ts` now asks the platform in every mode and stores the answer in the boot state before the first render. `showsNotOffered()` of `boot/state.ts` is `true` unless the setting says `false`. `resolveTelemetryConfig` is gone.

3. **What is hidden.** The rule is in one place, `useOrganizationFeatures` (`isHidden`, `hidesNotOffered` and `isAwaited`). These places use it:

   | Place | File |
   | --- | --- |
   | The credential kinds | `CredentialKindsField.vue` |
   | The levels and the boxes of Only these machines get secrets | `SecretsPolicyCard.vue` |
   | The HSM row of Key-encryption keys | `SecretsKeysCard.vue` |
   | The cards Certificate authority, Bring your own key and Recipients (HYOK), and the waiting | `settings.vue` |
   | The line "Not offered" of an organization | `OrganizationPlan.vue` |

   Something that the project uses stays with its warning, and so does everything that is only not in the plan. When the features can't be read, everything is shown.

4. **The mock mode.** `client-handlers.ts` answers the configuration of the clients. `window.storytellerMock.showNotOffered(false)` or `VITE_SHOW_NOT_OFFERED=false npm run dev:mock` shows the other look.

5. **The automation tests.** `FeatureLimits.TurnOnAsync` skips a test when its control is left out of a card that has loaded. The tests that need the Certificate authority, a box of Only these machines get secrets, or BYOK or HYOK do the same. No Testiny case changed: no case expects "This deployment doesn't offer it.". Case 158 and steps of two others name the Certificate authority, which is there while the setting is on. With the setting off and no certificates, their tests skip or accept its absence.

6. **Documentation and the hosted platform.** `own-configuration.md` has the new section "What the admin UI shows". The README of the admin UI, `key-values.md`, `automation-tests.md`, the README of the deployment, `CLAUDE.md` and the public pages `admin-ui.md` and `release-notes.md` follow. The production runbook has the step "What the admin UI leaves out". **It was not run.** The operator runs it once the API and the admin UI of this change are deployed:

   ```powershell
   sform story config set exe.42.storyteller.system -x "Clients.AdminUi.ShowNotOffered=false" -p 42dotnet.main -v default
   ```

7. **Checks.** All ran on the branch, which is based on the newest `main` (`f5f3d3f87`). "Final" means the last state of the code that the check covers.

   | Check | State | Result |
   | --- | --- | --- |
   | `Api.Functions/test`, Debug and Release | final | 9700 pass; 9699 pass, 1 skipped |
   | `Cli/test` | final | 3298 pass, 7 skipped |
   | Lint and type check of the admin UI | final | pass; the 4 lint warnings are in files that this change doesn't touch |
   | `npm test` | final | 185 files, 3876 tests pass |
   | Playwright on the mock, every spec except `visual`, desktop and mobile, in three parts | final | 697 pass, 30 skipped, 1 failed once (see below) |
   | The screenshots of `visual.spec.ts`, in the Playwright Linux image | final | 104 pass, no new baseline |
   | Admin suite `Checks` and `Narration` | final | 308 pass |
   | Admin suite `ChromiumChecks`, four runs | final | 63 pass in each |
   | Journeys `Checks` | final | 53 pass, 1 skipped |
   | Settings tests, `KeyValueSecretTests` and `MonitorAuditTests` against the mock build | final | 30 pass |
   | Elementary tests against the mock build | final | 10 pass |
   | `npm run build` of the docs site | final | pass |

   The flow "a stale sign-in is confirmed before the deletion dialog opens" (`deletion.spec.ts`) failed once: the notice "You signed in again" did not appear. It passed 12 of 12 repeats on a quiet computer. With 18 workers it failed in 4 and in 1 of 60 runs on this branch, and in 19 of 60 on a build of `main`. So it is an older weakness under load, and it was left as it is.

8. **Corrected after a review of the change.** Three independent reviewers read the change, and two others tried to refute what they found. Six of seven findings held:
   - After a failed read of the features on another page, the settings showed the options first and then took them away. The page now waits for its own first answer.
   - A Contributor's link to `#secrets` waited for the machine policy also with the setting on. It waits only where the Certificate authority may be left out.
   - The automation tests took a renamed control for one that is left out. They now compare with the known names, so a renamed kind or level fails the test.
   - Four tests failed instead of skipping in a deployment without HYOK (cases 211, 188, 32 and 89).
   - `SettingsProjectTests` required that the BYOK and HYOK cards are missing whenever their level is. A saved key or recipient keeps its card.
   - `own-configuration.md` named a method that no longer exists, and `key-values.md` did not say that a level can be left out.

9. **Different from the spec.**
   - `isAwaited` ends with the first answer that the page itself gets, also a failed one. A page that waited for every later read would take its content away again.
   - `StandInPageLimit` is new. The stand-in page tests started about 60 browsers at once, and some ran into their time-outs. At most eight run now.

10. **Not checked.** Nothing ran against a deployed API or admin UI with the setting off. The committed screenshots cover the pages with the setting on only.

11. **After the first run of the pull request.**
   - **Fixed, from the bot review:** a value of `/app-config.json` that is neither a boolean nor a text, such as `[false]`, counted as `false`, and some objects stopped the start of the app. The next source counts now. Three new unit tests failed before the fix.
   - **Fixed, from the bot review:** the check in the runbook did not say that a project keeps the kinds it has. It now asks for a project that never used them.
   - **Fixed, from CI:** the unit test about a failed read on another page mounted the settings twice and ran into the limit of 5 seconds on the runner. It mounts them once now, and still fails without either of the two corrections it covers.
   - **Recordings:** the 19 tests that changed or use changed code were recorded and published to their cases. The output of 18 is the same as before. In case 17 only the name of the HSM key differs (`hsm-…`), which comes from [424-597](https://linear.app/424fun/issue/424-597). The reviews of the recordings name six gaps. None of them comes from this change.
