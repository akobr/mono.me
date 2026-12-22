# Journey automation tests

Journeys of the 2S Platform: tests whose steps cross the admin UI (in a browser, through **Playwright**), the source build of `sform` (out of process) and the Storyteller API (over HTTP) of one deployment, under **TUnit**, on the reusable libraries `42.Testing.UI.Automation.*` (`src/Libraries/Testing/UI.Automation.*`) and the Platform's shared projects: [`42.Platform.Automation.Shared`](../Automation.Shared/README.md), [`42.Platform.UI.Admin.Automation`](../UI.Admin.Automation/README.md) and [`42.Platform.Cli.Automation`](../Cli.Automation/README.md). No suite references another.

**Documentation:** [Journey Automation Tests](../../../docs/Platform/Journeys.AutomationTests/automation-tests.md) (the rule of one suite at a time, running, settings and profiles, the target check, writing a journey, the case files, the checks, CI, troubleshooting) and the guide's [13 Journeys](../../../docs/Libraries/Testing/UI.Automation/guide/13-journeys.md). Spec: [2026-12-21 Journeys](../../../docs/Libraries/Testing/UI.Automation/specs/2026-12-21%20Journeys.md). Every case and its journey: [test-cases.md](../../../docs/Platform/Journeys.AutomationTests/test-cases.md).

**The journeys lease the admin suite's pool** (the same users and user secrets): never run the admin suite and the journeys at the same time against one target.

```bash
dotnet build src/Platform/Journeys.AutomationTests/src                                                      # builds sform too
pwsh src/Platform/Journeys.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install chromium             # once: Playwright 1.63's Chromium

dotnet test --project src/Platform/Journeys.AutomationTests/src                                             # without Target:BaseUrl: the checks run, the journeys skip
UITESTS_PROFILE=dev dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/**[Category=Journey]"   # the local admin UI (:5173) and API (:7071)
```

| Path | Contents |
|---|---|
| `src/JourneyAutomationSetup.cs` | The setup (`[assembly: UiAutomationSetup<…>]`, `ReportResults`, `ConfiguredRetry`): the AuthKit sign-in of the admin UI, repository mode as the only case system, the settings' checks, and the target check (the admin UI, then `GET v1/auth/configuration` of the API) |
| `src/JourneyTest.cs` | The base class of a journey: `Target`, `ApiBaseUrl`, `App`, `PlatformData`, `Sform` (a `SformSession`), `Api` (`Scope.CreateHttpClient`), `Organization` (`OrganizationSteps`), `RequiredUser` by `[UserRole]`, the clean-up hook `CleanUpJourneyAsync` and the sealed `CleanUpAsync`; the category `Journey` and `[ParallelLimiter<JourneyLimit>]` |
| `src/JourneyLimit.cs`, `src/JourneySettings.cs`, `src/JourneyTarget.cs`, `src/JourneyCategories.cs` | At most `Journeys:MaxParallel` journeys at once (and never more than `BrowserStack:MaxParallelSessions` on BrowserStack), the `Journeys` section, `Target:ApiBaseUrl`, the categories `Journey` and `Checks` |
| `src/testsettings*.json` | The committed defaults (the admin suite's pool in its order, `Output:Normalize`, repository mode) and the profiles `dev` and `recording` |
| `src/Tests/<Area>/` | The journeys, one class per area: `Tests/Configurations/ConfigurationJourneyTests` (JRN-CFG-01) |
| `src/Checks/` | The plain tests of the category `Checks`, no target: the case files against the journeys and the index, every journey a `JourneyTest`, the settings' checks and the limit, the API part of the target check |

The case files are in [`docs/Platform/Journeys.AutomationTests/cases/`](../../../docs/Platform/Journeys.AutomationTests/cases/), copied to `cases/` of the output by the build. CI: [`Platform.Journeys.AutomationTests.yml`](../../../.github/workflows/Platform.Journeys.AutomationTests.yml) by hand (a deployed target, or the platform started in the job with `local_platform`), and [`Platform.Journeys.AutomationTests-checks.yml`](../../../.github/workflows/Platform.Journeys.AutomationTests-checks.yml) on pull requests ([CI](../../../docs/Platform/Journeys.AutomationTests/automation-tests.md#ci-platformjourneysautomationtestsyml)).
