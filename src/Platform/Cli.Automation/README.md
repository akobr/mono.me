# Platform automation: sform

`42.Platform.Cli.Automation` (namespace `_42.Platform.Cli.Automation`, `net10.0`, not packable, no test engine): what runs the real `sform` out of process, shared by the suites that use it. Its users are the CLI's suite ([`src/Platform/Cli.AutomationTests`](../Cli.AutomationTests/README.md)) and the journeys ([`src/Platform/Journeys.AutomationTests`](../Journeys.AutomationTests/README.md)). It references the engine-neutral runtime of the UI automation framework and [`42.Platform.Automation.Shared`](../Automation.Shared/README.md) (imported globally). It has no test project of its own: the CLI suite's self tests cover it, and see its internals (`InternalsVisibleTo` `42.Platform.Cli.AutomationTests`).

| Path | Contents |
|---|---|
| `src/Cli.Automation.csproj` | The project reference of `src/Platform/Cli/src` as build output (`OutputItemType` `SformBuildOutput`, its assembly not referenced): building this project, or any project that references it, builds `sform`. The target `RecordSformPath` records the path of the built `42.Platform.Cli.dll` as `[assembly: AssemblyMetadata("SformPath", …)]` of this assembly |
| `src/CliSettings.cs` | The `Cli` section: `Path`, `TimeoutMs`, `KeepWorkingDirectories` |
| `src/Running/` | `SformRunner`, `SformRunOptions`, `SformResult` with its assertions, `SformProcess`, `CliExit`, the environment built from scratch, `SformLocator` (the path of `sform`: `Cli:Path`, else the recorded build), escape sequences, JSON, the secrets sform prints; `SformSession` (the runs of one test as machines in a working directory, each a `command` observation of the output model); `Processes/` (redirected, Windows ConPTY, Linux `script`), `Terminal/` (the keys) |
| `src/Access/` | The homes (`SFORM_HOME`) and working directories (outside the artifacts), the device code sign-in and the AuthKit device page, the machines (`MachineCatalog`, `MachineCredentials`, `MachineCreation`, `CreatedMachine`), another pool user (`SformActor`, `AccountOutput`) |
| `src/Data/CliData.cs` | The CLI's generated names (`rst.cli-<runId>-…`, `cli_<runId>.…`), each a placeholder of the output model |
| `src/Steps/ConfigurationExportSteps.cs` | The step class of exports: `ExportAsync(machine, key, file)`, `sform story config export <key> --export <file> --format json` as the machine, the document of the file |

`SformLocator.RecordedPath` reads the path from this assembly, so the path is there for every suite that references the project. A copy of a suite's output without its build has no path: `The path of sform is unknown: the build recorded none (build the tests with dotnet build, which builds src/Platform/Cli/src too), and Cli:Path is not set.` A recorded path whose build is gone: `sform is not built at '…'; build the tests with dotnet build, which builds src/Platform/Cli/src too, or set Cli:Path.`

A step class (every type in `src/Steps/`, and every type whose name ends in `Steps`) does what a user does and never narrates; the admin suite's `StepClassTests` checks it ([guide, chapter 12](../../../docs/Libraries/Testing/UI.Automation/guide/12-step-libraries-and-shared-fixtures.md)). The workflows `Platform.Cli.UnitTests` and `Platform.Journeys.AutomationTests-checks` check a change of this folder.

```bash
dotnet build src/Platform/Cli.Automation/src                                                                  # builds sform too
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"
```
