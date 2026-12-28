# Use sform without .NET: standalone builds, an npm package, and `sform run`

Linear: [424-336](https://linear.app/424fun/issue/424-336). Blocked by 424-330 for the first public release only (it publishes `sform` itself); nothing here needs it to be built and tested.

## Problem

- **`sform` needs the .NET 10 SDK.** `dotnet tool install 42.Platform.Cli` is the only way to install it. A Node or a Python team that only wants its configuration has to install .NET first.
- **There is no way to start an app with its configuration.** `sform story config <key> -r -f env > .env` writes every secret to a file, and `sform story config export` is made for a CI job: it writes to `GITHUB_ENV` or a file, and prints masks.

## Current State

- `src/Platform/Cli/src/Cli.csproj` packs a framework-dependent dotnet tool (`PackAsTool`, `ToolCommandName` `sform`). No project, script or workflow publishes a self-contained build. `app.config.json` must be next to the executable (`Startup.AddConfigurationFiles`, `optional: false`).
- **The packed defaults fit a developer, not a release:** `app.config.json` names `http://localhost:7071/api` and an AuthKit client that is not the one of the hosted platform. A configured `authentication.provider` wins over the discovery (`AuthenticationConfigurationResolver.ResolveAsync`), so changing the address alone signs in with the wrong client. `GET https://api.2s.42for.net/api/v1/auth/configuration` answers the right one.
- **`sform --version` prints the version of `42.CLI.Toolkit`**, because `SetLongVersionGetter` reads `Assembly.GetExecutingAssembly()` (`src/Libraries/CLI/Toolkit/src/CommandLineApplicationExtensions.cs`). `DbCreator` has the same fault.
- **Logs and two caches go next to the executable** (`CliPaths.StateDirectory`): lost in a folder that cannot be written (`/opt`, a global npm prefix), and litter in one that can (`~/bin`).
- **Sign-in crashes on a Linux machine without `libsecret`** ("Total mayhem", exit `1`, `DllNotFoundException` from `ProtectedTokenStore.ReadAsync`), measured in `python:3.13-slim`. Machines without .NET are exactly the ones where this shows.
- `ConfigExportCommand`, `ConfigurationReads`, `ConfigurationMasks.FindUnresolved` and `ConfigurationFormatter.ToEnvironmentVariables` have what `run` needs: the resolved read with the reason of withheld secrets, the check for unresolved bindings, and names with raw values.
- **Command line (McMaster 5.1.0):** `AllowArgumentSeparator` and `ResponseFileHandling` are settings of each command, not inherited; after `--` every token is taken as it is into `RemainingArguments`.
- **Ctrl+C (McMaster `CommandLineLifetime`):** it cancels the key, stops the host, and `RunCommandLineApplicationAsync` returns `0` while the command is still running. A child that a command awaits would be abandoned.
- **PowerShell drops the first `--`** in front of a `.ps1` script, and npm installs `.ps1` shims (`sform.ps1`, `npx.ps1`). Measured in 5.1 and 7: `sform run key -- npm run dev -- --port 3` arrives as `run key npm run dev -- --port 3`.
- Measured, self-contained single file: 82 MB and a start of 1.0–1.4 s without ReadyToRun, 113 MB (48 MB compressed) and about 0.5 s with it.

## Proposed Changes

### 1. `sform run`

```text
sform run <key> [--prefix <PREFIX>] [--override] [-p <org.project>] [-v <view>] -- <command> [arguments]
```

A command of the root (`Commands/RunCommand.cs`, `CommandNames.RUN`), for contributors with secrets. It reads the resolved configuration, turns it into variables by the rules of the `env` format, and starts the command with them.

**The decisions the issue asks for**

| Question | Decision | Why |
|---|---|---|
| A secret that is withheld | Refuse before the start, exit `2`, with the reason and its remedy. No option turns this off | A missing value must not start the app silently |
| A binding that was not resolved | The same: when a resolved string starts with `@`, the effective document is read too, and every binding that stayed its expression is named by its path | A caller without the right to secrets gets the expressions without a header |
| The prefix | None by default, `--prefix APP_` on request | An app expects `DATABASE_URL` or `VITE_*`; the variables live in one process, not in every later step of a job as with `GITHUB_ENV` |
| A variable that exists already | The existing one wins, and one line on standard error names each variable that differed. `--override` lets the configuration win | The order of the platform: local configuration over the platform's. `PORT=4000 sform run …` works |

**Rules**

- **Names that change how programs start are refused** (exit `2`, `--prefix` is the remedy), also when the variable exists: `PATH`, `NODE_OPTIONS`, `LD_*`, `DYLD_*`, `DOTNET_*`, `NPM_CONFIG_*` and the rest of the list of `story config export`. An author of the configuration must not choose what a developer's machine loads. The names that only the runner of GitHub Actions reads (`GITHUB_*`, `RUNNER_*`, `ACTIONS_*`, `INPUT_*`, `STATE_*`) and `ENV` are allowed here. The list moves from `GitHubEnvironmentFile` into `Commands/Configuration/ReservedVariables.cs`, which both use.
- **Values** with U+0000, or longer than 32,767 characters as `NAME=value`, are refused by name.
- The names compare without case on Windows, and exactly elsewhere, as the system does.
- An empty configuration starts the command, with a line that says so.
- **Messages:** every line of `sform` goes to standard error, names and paths only, never a value; a refusal ends with "Nothing was started." The standard output belongs to the command, so the messages that `Program` prints for a failed sign-in, a refused request, an unreachable service or a crash go to standard error too for this command.
- **Nothing is written to disk** and no value is logged or reported.
- `--` is always documented, and optional, because of PowerShell: the first token that is no option of `run` starts the command. A token that starts with `-` there is an unknown option, not a command.
- **The whole environment of `sform` is passed on**, with the credentials of a machine (`STORYTELLER_*`) when it has them. An app that reads the platform itself needs them, and it is what every other start of a process does.

**Exit codes.** The code of the command is returned as it is (`128 + signal` on Linux and macOS when a signal ended it). When nothing was started: `-1` for the command line, `2` for a wrong input, a refusal, or a command that was not found or cannot be started, `3` for a failure of the service or a configuration that changed between the two reads, `44` for the sign-in, `40` when Ctrl+C came before the start.

**Starting the command**

- `RunCommand` only prepares a `ProcessStartInfo` and leaves it in the singleton `PendingCommand`. `Program.Main` starts it after the host has ended, so McMaster's handling of Ctrl+C is over. When the run was cancelled, nothing starts.
- `Services/Processes/CommandLocator.cs` finds the program as the shell does (`PATH`, on Windows `PATHEXT`, on Unix only a file with an execute bit), on `EditorService.FindExecutable`, and always passes a full path: `Process.Start` alone looks into the folder of `sform` and the current folder first.
- **Windows batch files** (`npm`, `npx`, `pnpm`, `vite` are `.cmd` files) run through `cmd.exe /e:on /v:off /d /c "…"`, with a command line of our own (`Services/Processes/BatchCommandLine.cs`): every argument in quotes that needs them, `"` doubled, `%` kept from expanding, and an argument with a line break refused, because cmd cannot carry it. `ArgumentList` quotes for C programs, not for cmd, and `&` in an argument would run a second command.
- `Services/Processes/ChildProcess.cs` starts it with `UseShellExecute = false`, the inherited standard streams and folder, and waits. Signals: Ctrl+C and Ctrl+Break reach the whole process group from the terminal, so `sform` only ignores them; on Unix it passes on `SIGTERM`, `SIGHUP` and `SIGQUIT`, and `SIGINT` when none of its streams is a terminal.
- **Telemetry** goes out while the command runs, with the outcome of `sform` (`success`, `0`, the time until the start), never the command's code or its time.

### 2. Fixes a machine without .NET needs

1. **Token store:** when `libsecret` or the keyring cannot be used, `ProtectedTokenStore` ends with an `AuthenticationException` of the reason `Configuration` (exit `2`): what is missing, and the way without it (`SFORM_HOME` with `SFORM_TOKEN_STORE=file`).
2. **State directory:** a standalone build keeps its logs and caches in the user's `.42for.net` folder. `CliPaths` gets the kind of the build; the dotnet tool stays as it is.
3. **`--version`:** `SetLongVersionGetter(Assembly)` in the Toolkit; `sform` and `DbCreator` pass their own assembly.

### 3. The standalone build

`-p:SformStandalone=true` in `Cli.csproj`: self-contained, one file, ReadyToRun, no symbols, not trimmed (McMaster, the options binder and Newtonsoft.Json use reflection), `InvariantGlobalization` on Linux (no ICU in slim images), and the constant `STANDALONE`. The license and the notices of the .NET runtime are published next to it.

`src/Platform/Cli/standalone/` holds the scripts (Node, no dependencies) and their tests:

| File | Purpose |
|---|---|
| `src/targets.mjs` | The six builds: runtime id, npm `os`, `cpu` and `libc`, archive and executable |
| `src/build.mjs` | `dotnet publish`, the staged folder and the archive of one build |
| `src/release-config.mjs` | `app.config.json` of a release: `https://api.2s.42for.net/api`, and no `authentication` section, so the platform names its own sign-in |
| `src/checksums.mjs` | `SHA256SUMS` over the archives |
| `src/npm.mjs` | The npm packages out of the archives |
| `src/launcher/` | The npm package `@42for.net/sform` |
| `src/smoke.mjs` | Runs a built `sform` against a stand-in API: version, `run`, exit codes, a withheld secret, `SIGTERM` |

**Archives:** `sform-<version>-<rid>.zip` for `win-x64` and `win-arm64`, `.tar.gz` for `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64` (it keeps the execute bit), each with `sform`, `app.config.json`, `LICENSE`, `THIRD-PARTY-NOTICES.md` and `dotnet/` (the runtime's license and notices). Linux means glibc; Alpine is not supported. The builds are not signed or notarized, which needs certificates the project does not have; the docs say what macOS and Windows then ask.

### 4. The npm package

- `@42for.net/sform`: one plain JavaScript file as `bin`, no install script, and the six platform packages `@42for.net/sform-<os>-<cpu>` as `optionalDependencies` of exactly its version. npm installs the one that fits (`os`, `cpu`, `libc`).
- The launcher starts the executable with the inherited streams, returns its exit code, ends with the same signal, and passes on `SIGTERM` and `SIGHUP`. A platform without a build, or an installation without optional dependencies, gets a message that says which.
- The version is the one of the CLI (`NpmPackageVersion` of the versioning), published as `latest`: `sform` has only one line of versions.

### 5. The release workflow

`.github/workflows/Platform.Cli-release.yml`, by hand, a dry run unless `publish` is set, and as a check of a pull request that changes the standalone build.

1. `check`: the branch (`publish` from `main` only) and that the tag does not exist.
2. `tests`: `Platform.Cli.UnitTests.yml`, which becomes callable.
3. `build`: one job per build on a machine of its own kind (`windows-latest`, `windows-11-arm`, `ubuntu-22.04`, `ubuntu-22.04-arm`, `macos-15-intel`, `macos-latest`), with the smoke test.
4. `pack`: `SHA256SUMS` and the npm packages, out of the archives.
5. `npm-test`: installs the packed npm packages on the same six machines and runs the smoke test through the launcher.
6. `publish-npm` (environment `prod.42.Platform.Cli`, secret `NPM_TOKEN`, provenance): the platform packages first, the launcher last; a version that exists is skipped, so a run that failed half-way can run again.
7. `release`: the GitHub release `Platform/Cli/v.<version>`, the tag format of `mrepo`, with the archives and `SHA256SUMS`, as a prerelease and never as the latest release of the repository.

The owner creates the environment and its secret. The first release waits for 424-330.

### 6. Tests

- **Unit tests** (`src/Platform/Cli/test`): the command and its options, every refusal, the precedence, the locator, the command line of cmd, the state directory, the token store's message, the version; and process tests that start the built `sform` with a stand-in API and a probe program (`src/Platform/Cli/testprobe`): values, arguments, input, exit code, a `.cmd` file, an empty standard output on every failure, and no value on disk.
- **Node tests** (`node --test`) of the scripts and the launcher.
- **Automation cases:** `Configurations/ConfigRunTests`, `CFG-RUN-01` onwards, as case files of repository mode, because creating cases in Testiny is the owner's step; the catalogue, the coverage and the counts follow. A self test covers the withheld secret, which a target cannot be made to answer on demand.

### 7. Documentation

- `docs/42for.net/platform/documentation/node-python.md`: the guide for Node and Python.
- `docs/42for.net/cli/sform.md`: installation without .NET, `Start an app with its configuration`, exit codes, files; `install.md`, `documentation/cli.md`, `index.md`, `formats.md`, `cheat-sheet.md`, `quick-start.md` and the road map where they name the ways to install `sform` or to get a configuration.
- `docs/Platform/Storyteller/configuration-formats.md` and `authentication.md`, `docs/github/workflows.md`, `docs/github/naming-convention.md`, the docs of the CLI automation tests, and `CLAUDE.md`.

### Out of scope

- Loaders for Node and Python that refresh while the app runs (the issue).
- Alpine and other musl systems, signing and notarizing, package managers such as Homebrew or winget.
- The NuGet package of `sform` and its defaults (424-330).
- A restart of the app when the configuration changes.
