# 42.Testing.UI.Automation.Runtime

The engine-neutral runtime of the 42 UI automation framework on **Playwright** (`Microsoft.Playwright` 1.63.0):

- **Settings** in layers: `testsettings.json`, `testsettings.<profile>.json` (`UITESTS_PROFILE`), `testsettings.local.json`, the test assembly's user secrets, `UITESTS_*` variables and the engine's parameters; validated, logged with secrets as `***` (a connection string too, and the query of a container's URL as `?***`); without `Target:BaseUrl` every UI test is skipped. The secrets' values (and the pool users' e-mails) are `***` in every report's failure, stack trace and output, also where a Playwright call log kept what a fill typed.
- **Browsers**: the local Playwright browsers, or **BrowserStack** over its Playwright endpoint (session per test or per class, named and marked passed or failed, limited to the plan's sessions; typed values and storage states masked in BrowserStack's logs); mobile by device emulation.
- **Users**: a pool of pre-provisioned users leased per test by role, signed in once per session through the project's `ISignInFlow`, with the storage state cached in memory.
- **Tests without a browser**: `TestScopeOptions.Browser = false` leases the users and keeps the artifacts but opens no browser; `TestScope.OpenBrowserAsync` opens a context on demand, `AttachTextAsync` attaches redacted text, `AddSecret` masks a value created during the test, and `BrowserProviderStart.OnFirstLease` starts the browser provider only for the first test that asks for one.
- **The target check**: `IUiAutomationSetup.CheckTargetAsync` checks once, on a signed-in page, that the target can run the tests; a failure fails every UI test at once with its message. A setup with `TargetCheckUsesBrowser => false` gets no page and opens a context only when it needs one.
- **Seeded data** (`SeededData`, Bogus), **artifacts** per test (screenshot, trace, video, console log) and a **reporting dispatcher** with batching, back-off, run warnings and a replayable `results.jsonl`.
- **The plan of a run** (namespace `_42.Testing.UI.Automation.Runtime.Planning`): `plan.json` next to `results.jsonl`, with every selected test, its categories, its case ids by system (`PlanCases`, without asking an external system), whether it is reported, its variant, the skip of an attribute and its parallel constraints, and the run's filter and seed. `RunPlan.Create` makes it canonical, so two runs of one commit with the same settings give the same plan, apart from a random seed that a run with a target draws and a comparison leaves out; `RunPlanFile` writes and reads it (schema `42.ui-automation.plan.v1`), and `RunPlan.Compare` lists the tests added, removed or changed, which a run logs against the plan of `Execution:ComparePlan`.
- **Test management**: the setup's `TestManagementProviders`, each capability taken from every provider that has it: the reporters of `Reporting:Systems`, and, while a provider's `Reporting:<System>` section exists, the steps of its cases and the publishing of recordings. **The case system** (`CaseSystem`, namespace `_42.Testing.UI.Automation.Runtime.Reporting`) is the one system whose cases and recordings the tools around a suite read: `Reporting:CaseSystem`, or the one configured system that reads cases; a setting it cannot resolve throws `UiAutomationSettingsException`, whose message names `Reporting:CaseSystem`.
- **The recording store** of `Recording:Store`: `Folder` (built in, `Recording:Store:Folder:Path`, each file created new) or a kind of the setup's `RecordingStoreProviders` (e.g. `AzureBlob`), under `Recording:Store:Prefix`. Checked and made whenever the section exists, also outside recording mode; the providers get it as `IRecordingStore` of their services, and `AutomationSession.RecordingStore` is the session's.
- **JSON models** (`ScenarioModels`, namespace `_42.Testing.UI.Automation.Runtime.Scenarios`): the variants of a test method, kept in `<Class>.json` next to `<Class>.cs` and embedded with `<EmbeddedResource Include="Tests\**\*.json" />`. Each variant has its descriptors (`$name`, and the optional `$case`, `$labels` and `$skip`) and its model, which `ScenarioVariant.Bind` binds to the test's record. `Find(type)` reads and checks a class's file once. A wrong file is one `ScenarioModelException` with every problem, each naming the file, the method, the variant and the path. The reader knows no engine: `42.Testing.UI.Automation.Runtime.TUnit` turns the variants into TUnit's data rows.

A project describes itself in one `IUiAutomationSetup` (its sign-in flows, test management providers, recording stores, reviewers, validation and target check). An engine adapter drives `AutomationSession` and `TestScope`; for TUnit that is `42.Testing.UI.Automation.Runtime.TUnit`.

```jsonc
// testsettings.json
{
  "Target": { "BaseUrl": "", "SignIn": "MySignIn" },
  "Browser": { "Provider": "Local", "Engine": "chromium", "Headless": true },
  "Execution": { "MaxParallelTests": 4, "Trace": "OnFailure" },
  "Users": { "Pool": [ { "Email": "ui-test-01@example.com", "Roles": [ "Owner" ] } ] }
}
```

Documentation: [UI Automation](https://github.com/akobr/mono.me/blob/main/docs/Libraries/Testing/UI.Automation/readme.md), with the reference of every setting.
