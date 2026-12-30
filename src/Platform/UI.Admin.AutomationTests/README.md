# Admin UI automation tests

Browser tests of the integrated 2S Platform: the deployed admin UI (`src/Platform/ui.admin`), the real Storyteller API and the AuthKit sign-in, driven by **Playwright** under **TUnit**, on the reusable libraries `42.Testing.UI.Automation.*` (`src/Libraries/Testing/UI.Automation.*`). What drives the admin UI (the page objects, the data, the sign-in, the target and its check) is in the shared project [`42.Platform.UI.Admin.Automation`](../UI.Admin.Automation/README.md), which the journeys ([`src/Platform/Journeys.AutomationTests`](../Journeys.AutomationTests/README.md)) use too; the journeys lease this suite's pool, so never run both at the same time against one target.

**Documentation:** [Admin UI Automation Tests](../../../docs/Platform/UI.Admin.AutomationTests/automation-tests.md) (running, settings and profiles, users, the AuthKit checklist, the target check, the mock target, the Elementary set, the catalogue and its modes, Testiny, BrowserStack, the CI workflow, troubleshooting) and, for every setting and attribute of the framework, [UI Automation](../../../docs/Libraries/Testing/UI.Automation/readme.md). Specs: [UI Automation Testing Project](../../../docs/Platform/UI.Admin.AutomationTests/specs/2026-10-31%20UI%20Automation%20Testing%20Project.md) and [Initial Test Cases of the Admin UI and Their Automation](../../../docs/Platform/UI.Admin.AutomationTests/specs/2026-11-02%20Initial%20Test%20Cases%20of%20the%20Admin%20UI%20and%20Their%20Automation.md). Every case and its test: [test-cases.md](../../../docs/Platform/UI.Admin.AutomationTests/test-cases.md).

```bash
dotnet build src/Platform/UI.Admin.AutomationTests/src
pwsh src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install chromium firefox webkit   # once: Playwright 1.63's browsers

dotnet run --project src/Platform/UI.Admin.AutomationTests/src                                                   # skipped without Target:BaseUrl
UITESTS_PROFILE=dev dotnet run --project src/Platform/UI.Admin.AutomationTests/src                               # against the local dev server (port 5173)
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"   # the PR gate set
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src                              # against npm run dev:mock (:5174)
```

Run it with `dotnet run` (options after `--`) or `dotnet test --project src/Platform/UI.Admin.AutomationTests/src` (options without `--`); `dotnet test --solution 42.mono.slnx` runs it with the rest of the repository's tests on Microsoft.Testing.Platform, skipped without `Target:BaseUrl` (the committed default).

| Path | Contents |
|---|---|
| `src/PlatformAutomationSetup.cs` | The setup (`[assembly: UiAutomationSetup<…>]` and the other assembly attributes): AuthKit sign-in, the Testiny reporter, the settings' checks |
| `src/testsettings*.json` | The committed defaults and the profiles; the admin UI's `Target` keys are `PlatformTarget` of `UI.Admin.Automation`, and its check of the target before the first test is `PlatformTargetCheck` there |
| `src/PlatformTest*.cs` | The tests' base class: its target and routes, the roles and `Target:RoleProjects` with the mode skips (`PlatformTest.Roles.cs`), the helpers (`PlatformTest.Helpers.cs`), and the sections' partials |
| `src/Attributes/` | `[Area]`, `[DesktopOnly]`, `[PhoneOnly]`, `[MockOnly]`, `[DisposableProject]`, `[NoInputModel]`; `Role` and `[UserRole]` come from the shared [`42.Platform.Automation.Shared`](../Automation.Shared/README.md) (imported globally) |
| `src/Checks/` | The plain tests of the category `Checks`, no target: the regex options (`RegexOptionsTests`), the JSON models, one per test of a case or its reason for none (`ScenarioModelsTests`), the values their records refuse (`ModelValueTests`), their placeholders, each set by its test (`PlaceholderNamesTests`), the list of the cases against the code (`CaseListTests`), the cleanup, which deletes only what its run generated (`DisposableTargetsTests`), the step classes of the shared projects and the three suites (`StepClassTests`), the shared fixtures (`SharedFixtureTests`), the patterns of the `recording` profile, which hide only what changes in every run (`RecordingPatternsTests`), and the development guide's examples and links (`GuideExcerptTests`, `GuideLinkTests`). In the category `ChromiumChecks`, with a headless Chromium: the credentials that a dialog shows once are registered as secrets before a check can fail (`OneTimeSecretDialogTests`), and a test that needs a credential kind or a secret level that the project can't have is skipped with the reason (`FeatureLimitsTests`), and the check that no toast is shown and the check of the query fail when they must (`AppTests`) |
| `src/Narration/` | The checks of the category `Narration` (the narration of this suite's tests and of the journeys, `JourneyNarrationTests`), the case steps' snapshot `case-steps.json`, and the tools of the recordings: the selector, its source graph, the freshness check, the output diff |
| `scripts/` | `Record-Tests.ps1`, which records tests and publishes them to their cases, and `RecordingLinks.psm1`, which links its table to the comparison of two recordings in the recording player; Pester tests in `scripts/test/` |
| `src/Tests/<Area>/` | The tests: one folder per Testiny section, one class per sub-folder |
