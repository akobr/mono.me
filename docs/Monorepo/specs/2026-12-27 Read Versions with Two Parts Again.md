# Read versions with two parts again

Issue [424-502](https://linear.app/424fun/issue/424-502/mrepo-release-and-new-version-crash-since-the-update-to-semver-3), item 1 of phase 1 in [424-501](https://linear.app/424fun/issue/424-501/create-cli-automation-tests-for-mrepo-on-tholistic).

## Problem

`mrepo` on `main` cannot read a version with two parts, such as `1.0` or `0.1-alpha`. The tool uses this format for its own default values, and `docs/Monorepo/versioning.md` uses it in every example. So:

- `mrepo release` crashes every time there is something to release.
- `mrepo new version` never creates a file.
- `mrepo update version` crashes in most cases, also when the offered version is accepted.
- `mrepo new project` and `mrepo new workstead` write `0.1-alpha` instead of the typed version, without a message.
- `mrepo show versions` prints `unknown` for the defined version.

The package `Semver` went from 2.3.0 to 3.0.0 in `1102f7986` (2025-04-08). The newest published tool (1.2.0) still has 2.3.0.

## Current State

From the code at `df7b49db5` and from runs of its build in a pseudo-terminal: all nine steps of the issue fail as described there. Paths are relative to `src/Monorepo/Cli/src/`.

**Cause 1: strict parsing.** `SemVersion.Parse` and `SemVersion.TryParse` without a style are strict in Semver 3 and need `major.minor.patch`. The CLI has 22 such calls:

| Place | What it reads | Result for `1.0` |
|---|---|---|
| `Versioning/VersionTemplate.cs:12`, `:38` | default values, `version.json`, answers | crash, or the version of the parent folder |
| `Extensions/ConsoleExtensions.cs:14` | answers (not used by any command) | crash |
| `Commands/New/NewWorksteadCommand.cs:104`, `NewProjectCommand.cs:178` | answers | replaced by `0.1-alpha` |
| `Commands/New/NewPackageCommand.cs:88`, `Commands/Update/UpdatePackageCommand.cs:138` | the argument | ignored, the list of versions opens |
| `Model/Release.cs:113` | tags and their annotations | the release is not found |
| `Operations/Strategies/ExternalDependenciesOpStrategy.cs:66` | `Directory.Packages.props` | the package is not shown |
| `Operations/Strategies/ExactVersionsOpStrategy.cs:57`, `:110`, `:160` | the git version, a project file | `1.0.0` |
| `NuGet/NuGetFeedManager.cs:50-54`, `Versioning/PackageVersion.cs:24`, `:40`, `Operations/ItemOpsStrategy.cs` | the NuGet feed, code that nothing calls | not visible |

An answer that is not a version throws an `InvalidOperationException` in `ConsoleExtensions`, which the user sees as `Total mayhem, the tool is broken!`.

**Cause 2: one text as one prerelease identifier.** `5a777881f` (2025-04-08) passes the whole prerelease as one identifier. Semver 3 throws for an empty one (`1.0.0`) and for one with a dot (`beta.1`):

- `Commands/Release/ReleaseCommand.cs:203` and `Commands/Update/UpdateVersionCommand.cs:91`, for every fix after such a version;
- `Operations/Strategies/ExactVersionsOpStrategy.cs:123`, for a `<VersionSuffix>` such as `beta.1`. The issue does not name it. Nothing reaches it today, because the tool ignores `exclude: "version"` ([424-514](https://linear.app/424fun/issue/424-514)).

**Behind the two causes**, visible only after they are fixed:

- `Extensions/SemVersionExtensions.cs:9` (`ToTemplate`) always writes `major.minor`. A fix after `1.0.3` would make the tag `v.1.0.4` and write `1.0` to `version.json`.
- The same text loses the patch number when it is offered and accepted: `change version` in `mrepo release` offers `1.0` for `1.0.4`, and Enter would change the release to `1.0.0`.
- With only harmless or unknown changes, `mrepo release` offers the version of the last release, which already has its tag.
- `Commands/New/NewVersionCommand.cs:57-63` checks the argument and then writes the default value. `Commands/Update/UpdateVersionCommand.cs:39` never reads its argument.

The CLI has no tests. [PR 288](https://github.com/akobr/mono.me/pull/288) (424-179) adds the first test project, `src/Monorepo/Cli/test`, and is still open.

## Proposed Changes

### 1. One place that reads a version

New `Versioning/VersionText.cs` with `Parse` and `TryParse` in the style `SemVersionStyles.OptionalPatch`. It accepts `1.0`, `0.1-alpha`, `1.0-beta.1` and `1.2.3`, and refuses `2`, `v1.0`, `1.0.0.1` and any other text. `SemVersionStyles.Any` is too open: the text goes to `version.json` as it was typed, and `v1.0` or `2` do not belong there.

All 22 calls go through it, also those that never see a version with two parts. Then `SemVersion.Parse` and `SemVersion.TryParse` appear in one file, and the next call cannot be strict by accident.

A package version from the command line is still written in full (`3.2` becomes `3.2.0`), as it was with Semver 2. NuGet reads both the same.

### 2. The next version

`SemVersionExtensions` gets `GetNextMajor`, `GetNextMinor` and `GetNextPatch`, used by `release` and `update version`. The next patch is `WithPatch(Patch + 1).WithoutMetadata()`, which keeps every prerelease identifier:

| Before | Fix | Feature | Breaking change |
|---|---|---|---|
| `1.0.0` | `1.0.1` | `1.1.0` | `2.0.0` |
| `0.1.0-alpha` | `0.1.1-alpha` | `0.2.0` | `1.0.0` |
| `1.0.0-beta.1` | `1.0.1-beta.1` | `1.1.0` | `2.0.0` |

`ExactVersionsOpStrategy` reads prefix and suffix as one version, so `beta.1` works, and a suffix that is no prerelease (an MSBuild expression, an empty text) is left out instead of a crash.

### 3. `version.json` keeps its number of parts

A `version.json` with two parts lets git count the patch number; one with three parts holds it. The tool must not turn one into the other.

- `IVersionTemplate.HasPatch` says which of the two a template is.
- `VersionTemplate.CreateLike(IVersionTemplate? replaced, SemVersion version)` writes a calculated version with as many parts as the version it replaces, and with two parts when there is none.

| `version.json` | Fix after `1.0.3` | Feature | Breaking change |
|---|---|---|---|
| `1.0` | `1.0` (the release is `1.0.4`) | `1.1` | `2.0` |
| `1.0.3` | `1.0.4` | `1.1.0` | `2.0.0` |

So step 9 of the issue offers `1.1.0` instead of `1.1`, because its `version.json` has three parts. A version that the user types is always written as typed.

### 4. Questions about a version

`ConsoleExtensions.AskForVersionTemplate`:

- gives the question a validator, so a text that is not a version is refused with a message and the user can correct it;
- returns the offered template itself when its text is accepted, so `1.0` for `1.0.4` stays `1.0.4`.

`new project` and `new workstead` ask through it too, instead of replacing the answer.

`release` offers the next patch version when there are only harmless or unknown changes.

### 5. The version from the command line

- `mrepo new version 2.0.0` writes `2.0.0` and does not ask for the version. The other questions stay.
- `mrepo update version 2.0.0` shows the current and the new version, asks for the confirmation, and writes `2.0.0`. It does not look at the history, because nothing is calculated from it. Without any `version.json` it says so and ends with 42 (no work needed).
- A text that is not a version is refused with a message and exit code 2 (wrong input), before anything else happens.

### 6. Tests

New `src/Monorepo/Cli/test/Cli.UnitTests.csproj` (xUnit v3, Shouldly), with the same content and the same line in `42.mono.slnx` as in PR 288, so that the second of the two merges is trivial.

- `VersionText`, `VersionTemplate`, the next versions, `ReleasePreview` and `new VersionTemplate(Constants.DEFAULT_INITIAL_VERSION)`.
- A release tag with two parts, and a project file with a suffix such as `beta.1`.
- The commands themselves on a real git repository in a temporary folder, with the services of `Startup` and a console that answers from a script: `release` (first release, breaking change, feature, fix, harmless change), `update version`, `new version`, `new project`, `new workstead` and `show versions`.

The issue is also checked by hand: its nine steps run against the built tool in a pseudo-terminal, before and after.

### 7. Documentation

- `docs/Monorepo/versioning.md`: which versions the tool reads, and what two and three parts mean for it.
- `docs/Monorepo/mrepo-cli.md`: the argument of `new version` and `update version`.
- `CLAUDE.md`: the test project of the CLI.

## Not part of this change

- With two parts in `version.json`, the patch number of a build comes from the number of commits and can differ from the tag of the release (424-502, "Decide after the fix").
- Versions with `{height}`, and package versions such as `[1.0,2.0)` or `1.0.0.1` ([424-505](https://linear.app/424fun/issue/424-505)).
- A new `version.json` always has `"inherit": true`. In a repository without any `version.json` the version library refuses such a file, so `new version`, `new project` and `new workstead` still need one in the root first.
