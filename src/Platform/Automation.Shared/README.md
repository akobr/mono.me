# Platform automation: shared pieces

`42.Platform.Automation.Shared` (namespace `_42.Platform.Automation.Shared`, `net10.0`, not packable): the pieces the Platform's automation test projects share, on the engine-neutral runtime of the UI automation framework (`src/Libraries/Testing/UI.Automation.Runtime`, no test engine). Its users are the admin UI's suite ([`src/Platform/UI.Admin.AutomationTests`](../UI.Admin.AutomationTests/README.md)) and the CLI's ([spec](../../../docs/Platform/Cli.AutomationTests/specs/2026-11-08%20CLI%20Automation%20Testing%20Project.md), section 3.5).

| Path | Contents |
|---|---|
| `src/Access/AuthKitHostedPage.cs` | The steps on WorkOS' AuthKit hosted sign-in page: `EnterCredentialsAsync(page, email, password)` (Email, Continue or Continue with email, Password, Sign in; typed, not filled), `ContinueButton`, `PasswordOf(user)`, `TypeAsync`, `IsOnHost(url, site)` |
| `src/Access/AuthKitSignInFlow.cs` | The base of a project's `ISignInFlow` "AuthKit": `Name`, the `workos:*` local storage items of the sign-in; the project implements `SignInAsync` (how its application reaches the hosted page and comes back) and `IsSignedOutAsync` |
| `src/Role.cs`, `src/UserRoleAttribute.cs` | `Role` and `[UserRole(Role.X)]` on a test or its class; `UserRoleAttribute.Of(type, method)` reads it (the method's wins) |
| `src/PlatformRoles.cs` | The project role names as `Users:Pool` lists them, `Editing`, `Admin`, `Secrets`, and `RequirementOf(role)`: the pool user a role leases |
| `src/PlatformTargetSettings.cs`, `src/PlatformNames.cs` | The shared keys of `Target` (`Organization`, `Project`, `View`, `RoleProjects`; `RoleProjectOf(role)`, `Validate(errors)`, and `Placeholders()`, the names `organization`, `project` and `view` with their values, which both setups give as `IUiAutomationSetup.TargetPlaceholders`, so the target's names are placeholders of every test and facts of the run in `input.json`; the projects of `RoleProjects` are not among them) over the library's `TargetSettings`; a project derives its own `Target` type from it. `BaseUrl` is the admin UI's URL for the admin suite and the API's base (with `/api`) for the CLI's |
| `src/Steps/OrganizationSteps.cs` | The steps of an organization that both suites share: `CreateDisposableProjectAsync(name)` checks that the leased user is an Owner of `Target:Organization`, has the surface create the project, writes its key into the report's property `disposableProject` (`DisposableProjectProperty`) and names it `<disposable-project>` in the placeholders |
| `src/Steps/IProjectCreator.cs`, `src/Steps/DisposableProject.cs` | The surface that creates a project (the admin suite's `OverviewProjectCreator`, the CLI suite's `SformProjectCreator`), and the project with its one form of address, `Key` (`<organization>.<project>`, as `sform -p` takes it) |
| `test/` | `42.Platform.Automation.Shared.UnitTests` (xUnit v3, Shouldly): the target's validation and binding, the roles, `[UserRole]`, the names, the hosted page's checks that need no browser, and `OrganizationSteps` with a fake surface on a real scope (`Steps/OrganizationStepsTests.cs`) |

A step class (every type in `src/Steps/`, and every type whose name ends in `Steps`) does what a user does and never narrates: the test calls `Step(n, "…")` with the number of the step in its own case, and then the step class; a shared action of several steps has one method per step. The admin suite's `StepClassTests` (category `Checks`, no target) fails on a call of `Step` or `StepAsync` in one ([guide, chapter 12](../../../docs/Libraries/Testing/UI.Automation/guide/12-step-libraries-and-shared-fixtures.md)).

Page objects, target checks, API helpers and settings that only one project uses stay in that project; the documentation of the framework is [UI Automation](../../../docs/Libraries/Testing/UI.Automation/readme.md#tests-without-a-browser-automationtest).

A change of `src/` can change what the admin suite's recordings show. Its recording selector reads this folder too (`RecordingSelector.SourceFolders`), so `Record-Tests.ps1` selects every admin test that reaches a changed declaration, and the check `Platform.UI.Admin.Recordings-check` warns about their older recordings. The routine of a pull request that changes a page object applies here as well: record the tests the script selects, or with `-DirectOnly` only those the pull request changed, and the rest after the merge with the pipeline `Platform.UI.Admin.Recordings` ([Record a test](../../../docs/Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test)).

```bash
dotnet build src/Platform/Automation.Shared/src
dotnet test --project src/Platform/Automation.Shared/test
```
