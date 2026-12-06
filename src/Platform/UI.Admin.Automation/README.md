# Platform automation: the admin UI

`42.Platform.UI.Admin.Automation` (namespace `_42.Platform.UI.Admin.Automation`, `net10.0`, not packable): what drives the admin UI (`src/Platform/ui.admin`) in a browser, shared by the suites that test it. Its users are the admin UI's suite ([`src/Platform/UI.Admin.AutomationTests`](../UI.Admin.AutomationTests/README.md)) and the journeys ([`src/Platform/Journeys.AutomationTests`](../Journeys.AutomationTests/README.md)). It references the TUnit adapter of the UI automation framework for `TUnit.Core` (a page object skips a test with `Skip`), never the `TUnit` package, and [`42.Platform.Automation.Shared`](../Automation.Shared/README.md) (imported globally). It has no test project of its own: the admin suite's tests and checks cover it.

| Path | Contents |
|---|---|
| `src/PlatformTarget.cs` | The admin UI's `Target` keys over the shared `PlatformTargetSettings`: `MockScenario`, `EmailDomain`, `ApiTimeoutMs`, `ApiWriteTimeoutMs`, `IsMock`, and `ValidateAdminUi(errors)`, the checks both setups run |
| `src/PlatformTargetCheck.cs` | The check of the target before the first test: the organization, the project and the view open on a signed-in page, and the entries of `Target:RoleProjects` |
| `src/Access/AuthKitSignIn.cs` | The sign-in flow `AuthKit` of the admin UI, on the shared `AuthKitSignInFlow`, with the one-time question of the agreements |
| `src/Pages/` | The page objects: `App` (the shell), `AppRoutes`, a class per page and per part several pages share; each `partial`, a section's members in `<Type>.<Section>.cs`, all in this project |
| `src/Data/` | `PlatformData`, the generated names (`at-<run id>-…`, each a placeholder of the output model), with a partial per section, and `GraphTree` |
| `src/Support/` | What tests use besides the pages: `MockApi` and its responses (mock only), `StorytellerApi` (the API through the page's request context), `DisposableTargets` (the delete and the purge of a disposable project or organization through it), downloads, recorded requests, page scripts, `Eventually`, `UtcDates`, the files of key/value exports and view archives |
| `src/Steps/ConfigurationSteps.cs` | The step class of configurations: `CreateResponsibilityAsync`, `CreateUnitAsync`, `BulkCreateAsync`, `CreateAnnotationSchemaAsync`, `StoreVersionsAsync` |

A step class (every type in `src/Steps/`, and every type whose name ends in `Steps`) does what a user does and never narrates: the test calls `Step(n, "…")`, then the step class. The admin suite's `StepClassTests` (category `Checks`, no target) fails on a call of `Step` or `StepAsync` in one ([guide, chapter 12](../../../docs/Libraries/Testing/UI.Automation/guide/12-step-libraries-and-shared-fixtures.md)).

A change of `src/` can change what the admin suite's recordings show. Its recording selector reads this folder (`RecordingSelector.SourceFolders`), so `Record-Tests.ps1` selects every admin test that reaches a changed declaration, and `Platform.UI.Admin.Recordings-check` warns about their older recordings ([Record a test](../../../docs/Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test)). The workflows of both users check it: `Platform.UI.Admin.AutomationTests-checks` and `Platform.Journeys.AutomationTests-checks`.

```bash
dotnet build src/Platform/UI.Admin.Automation/src
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"
```
