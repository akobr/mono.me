# Help Links of sform account

## Overview

This follow-up of 424-414 changes three things in `sform account` (alias `sform login`) and `sform account register`, after the owner tried them. The exhibition line now reads `(the live demo)`. The next steps also follow a stored session. The new `general.showHelpLinks` setting turns every help link off. The plan is [2026-12-14 Help Links of sform account](../2026-12-14%20Help%20Links%20of%20sform%20account.md). It was delivered in two commits on the branch of the first change: one for the code and the tests, one for the documentation.

## What Was Done

### 1. The exhibition line

As planned. `NextStepsConsoleExtensions.WriteNextSteps` writes `  Exhibition:     https://exhibition.2s.42for.net (the live demo)`.

### 2. Next steps after a stored session

As planned. `AccountCommand` no longer has the flag `signedInNow`. It writes the next steps whenever it shows an account, after a new sign-in or a stored one:

- after the default project (exit `0`);
- after "No default project is set…" (exit `43`).

These stay as they were:

- the unregistered sentence and its onboarding;
- `-o` with a stored session of another organization;
- the machine sign-in;
- the failures.

The automation tests of a stored session (SGN-DEV-01, SGN-DEV-02) check lines with `ShouldContain`, so the added lines do not affect them. No next step names `account register`, so the target check is not affected either.

### 3. `general.showHelpLinks`

As planned:

- **The setting.** `GeneralOptions.ShowHelpLinks` defaults to `true`, and `app.config.json` ships `"showHelpLinks": true` next to `baseUrl`.
- **Where it applies.** `WriteNextSteps` and `WriteOnboarding` take `GeneralOptions` and decide on both the setting and `HostedPlatform.IsHostedApi(general.BaseUrl)`. `AccountCommand` and `AccountRegisterCommand` pass the options they already had.
- **With `false`.** No next steps, no onboarding lines, no QR code of the admin UI and no documentation line. The unregistered sentence, the exit codes and the QR code of the sign-in page stay.
- **The hosted check stays.** With `true`, the links of the hosted platform still need the hosted API.
- **Where to set it.** In `app.config.json`, or with `SFORM_general__showHelpLinks`. `sform.settings.json` does not provide the `general` section (`UserSettingsSchema.SectionNames`), which the plan records. No key of `sform account settings` was added, so no coverage case is needed.

Only the new line of `app.config.json` was committed. The working copy also holds a local change to `general.baseUrl` and `authentication.clientId` (the hosted API), which was left as it was.

### 4. Tests

As planned, in `src/Platform/Cli/test`:

- **The exhibition line.** The expected line changed in `AccountCommandSignInTests` and `AccountRegisterCommandTests`.
- **`AccountCommandSignInTests`, stored sessions.**
  - With a default project, the session ends with the next steps, and no device code is asked for.
  - Without one, they follow the hint (exit `43`).
- **`AccountCommandSignInTests`, help links off.**
  - No links after a new sign-in or a stored session, on the hosted API and on a local one.
  - No links without a default project.
  - An unregistered account gets its sentence alone, and nothing is written to the QR code writer.
- **`AccountRegisterCommandTests`.** With the links off, the output ends with the default project, on the hosted API and on a local one.
- **`StartupConfigurationTests`.**
  - The `app.config.json` that ships has the key, and it binds to `true`.
  - `false`, `False` and `true` bind as written.
  - A missing key binds to `true`.
  - The tests use in-memory values, not a process variable: the variable mechanism has its own test, and a process-wide `SFORM_general__…` could reach tests that run at the same time.

Runs:

- `dotnet test --project src/Platform/Cli/test` passed (2 704 tests).
- `Cli.AutomationTests` with `--treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"` passed (94 tests). The first run failed one self test, `StoryTree_InATerminal_ShowsTheProjectsName_ItsRedirectedOutputTheBuiltInTag`, on a file another process held. That test is not touched by this change, and it passed on the rerun.

### 5. Documentation

As planned:

- `docs/42for.net/cli/sform.md`:
  - **Next steps** says that the links follow every sign-in that shows the account;
  - the exhibition is "the live demo";
  - a new paragraph covers `general.showHelpLinks`, what it turns off and what stays, and `SFORM_general__showHelpLinks`.
- `docs/42for.net/install.md`: "every sign-in names the next steps".
