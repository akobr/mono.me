# Help Links of sform account

A follow-up of [QR Code and Next Steps in sform account](2026-12-14%20QR%20Code%20and%20Next%20Steps%20in%20sform%20account.md) (Linear 424-414), on the same branch, after the owner tried it.

## Problem

After a successful sign-in to the hosted platform, `sform account` (alias `sform login`) prints:

```
Next steps on the hosted 2S Platform:
  Admin UI:       https://app.2s.42for.net
  Exhibition:     https://exhibition.2s.42for.net (the live demo, read-only)
  Documentation:  https://42for.net/platform/documentation/
```

The owner wants three changes:

1. The exhibition line says `(the live demo)`, without `read-only`.
2. The same links also follow a stored session: `sform account` or `sform login` when the user is already logged in.
3. The links fit only the official, hosted 2S Platform, so the application configuration can turn them off with `general.showHelpLinks`.

## Current State

- `src/Platform/Cli/src/Output/NextStepsConsoleExtensions.cs`:
  - `WriteNextSteps(hostedApi)` writes an empty line. For the hosted API it then writes the four lines above; for any other API, `The documentation is at https://42for.net/platform/documentation/.`
  - `WriteOnboarding(hostedApi, qrCode)` follows the sentence that the account is not registered. For the hosted API it writes the admin UI's onboarding lines, the documentation line and the QR code of the admin UI; for any other API, only the documentation line.
- `src/Platform/Cli/src/Commands/Account/AccountCommand.cs`:
  - It writes the next steps only after a new sign-in (`signedInNow`), on exit `0` and on exit `43` without a default project.
  - A stored session ("You are already logged in as …") gets none: the plan held that the links would repeat on every run.
  - The onboarding follows the unregistered sentence after a new sign-in and after a stored session.
- `src/Platform/Cli/src/Commands/Account/AccountRegisterCommand.cs` writes the next steps after it created the account.
- `src/Platform/Cli/src/Configuration/GeneralOptions.cs` has `BaseUrl` and `UserAgent`, bound from the `general` section. The section comes from `app.config.json` next to the tool and from the variables `SFORM_general__<key>` (`Startup`). `sform.settings.json` provides only the sections `access`, `editor` and `output` (`UserSettingsSchema.SectionNames`).
- `HostedPlatform.IsHostedApi(general.baseUrl)` decides between the hosted links and the documentation alone.

## Proposed Changes

### 1. The exhibition line

`WriteNextSteps` writes `  Exhibition:     https://exhibition.2s.42for.net (the live demo)`.

### 2. Next steps after a stored session

`AccountCommand` writes the next steps whenever it shows an account, whether the sign-in is new or stored. That is after the default project (exit `0`), or after "No default project is set…" (exit `43`). The `signedInNow` flag goes away. Nothing else changes:

- the unregistered sentence and the onboarding;
- `-o` with a stored session of another organization (exit `2`, no account read, no links);
- a machine sign-in and any failure (no links).

### 3. `general.showHelpLinks`

- `GeneralOptions.ShowHelpLinks`, a `bool` that defaults to `true`. A missing key, or a value the binder cannot read, keeps the links.
- `app.config.json` gets `"showHelpLinks": true` in `general`, so the key can be found next to `baseUrl`. A build for another deployment sets it to `false`, and so can a user in the `app.config.json` of the installed tool, or with `SFORM_general__showHelpLinks=false` in the environment (for one run, or in a profile). `sform.settings.json` keeps its three sections.
- With `false`, `sform account` and `sform account register` write no help links at all:
  - no next steps, hosted or not;
  - no onboarding lines;
  - no QR code of the admin UI;
  - no documentation line.

  The unregistered sentence, which names `sform account register`, stays, as do the exit codes. The QR code of the sign-in page is not a help link and stays, with `SFORM_QR_CODE` as its switch.
- The hosted API check stays. With `true`, the links of the hosted platform still need `general.baseUrl` to be the hosted API; any other API gets the documentation line. The key can only turn links off: it never shows the hosted links for another platform.
- `NextStepsConsoleExtensions` takes the flag: `WriteNextSteps(GeneralOptions general)` and `WriteOnboarding(GeneralOptions general, IQrCodeWriter qrCode)`. Each decides on both `ShowHelpLinks` and `HostedPlatform.IsHostedApi(general.BaseUrl)`, so the two commands cannot drift apart.
- It is a key of the application configuration, not one of `sform account settings`, so the coverage checks of `Cli.AutomationTests` need no new case.

### 4. Tests

In `src/Platform/Cli/test`:

- The expected exhibition line, in `AccountCommandSignInTests` and `AccountRegisterCommandTests`.
- `AccountCommandSignInTests`:
  - a stored session now ends with the next steps, on exit `0` and on exit `43`;
  - with `ShowHelpLinks = false`, there are no next steps after a new sign-in or after a stored session;
  - with `ShowHelpLinks = false`, an unregistered account gets only its sentence, and no QR code of the admin UI is written.
- `AccountRegisterCommandTests`: with `ShowHelpLinks = false`, there are no next steps after the account is created.
- `Configuration/StartupConfigurationTests`, or a test of its kind:
  - the committed `app.config.json` binds `ShowHelpLinks = true`;
  - `SFORM_general__showHelpLinks=false` binds `false`;
  - a missing key binds `true`.
- The machine tests (`AccountCommandTests`) keep their exact lines.

### 5. Documentation

- `docs/42for.net/cli/sform.md`:
  - **Next steps** says that the links follow every sign-in to an account, also a stored one;
  - the new exhibition text;
  - `general.showHelpLinks`, next to the table of variables (`SFORM_<section>__<key>`).
- `docs/42for.net/install.md`: "a new sign-in" becomes "a sign-in".
- A review in `docs/Platform/Cli/specs/reviews/`.
