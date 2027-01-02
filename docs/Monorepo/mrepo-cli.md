# Commands

All commands of the CLI tool with their options, for looking up. New to the tool? Start with [getting started](getting-started.md).

```bash
dotnet tool install 42.Monorepo.Cli --global --prerelease
```

| Command | What it does |
| -- | -- |
| **Explore** | |
| [`info`](#info) | Shows the current item: its version, packages and references |
| [`list`](#list) | Shows the worksteads and projects |
| [`explain`](#explain) | Explains a well-known file or folder of a mono-repository |
| **Create** | |
| [`new repository`](#new-repository) | Creates a mono-repository in the current folder |
| [`new workstead`](#new-workstead), [`new project`](#new-project) | Creates a workstead or a .NET project |
| **Build and run** | |
| [`build`](#build) | Cleans, restores, builds, tests, packs or runs the current item |
| [`run`](#run) | Runs a script |
| **Packages** | |
| [`new package`](#new-package-and-update-package), [`update package`](#new-package-and-update-package) | Adds or changes the version of a package |
| [`fix packages`](#fix-packages) | Moves the versions of packages out of the projects |
| [`show packages`](#show-packages), [`show usages`](#show-usages), [`show dependency-tree`](#show-dependency-tree) | Shows packages and references |
| **Version and release** | |
| [`show versions`](#show-versions) | Shows all forms of the current version |
| [`new version`](#new-version), [`update version`](#update-version) | Creates or changes `version.json` |
| [`release`](#release), [`release tag`](#release-tag) | Prepares a release, and tags it after the merge, with questions or without |
| **CI/CD** | |
| [`trigger plan`](#trigger-plan), [`trigger run`](#trigger-run) | Shows which builds the commits start, and runs one of them |
| [`trigger history`](#trigger-history) | Shows which builds past commits should have started |

## How the commands work

- **The current folder decides.** The commands work with the current item: the project, the workstead or the repository of your folder. In `src/Shop/Api` a command works with the project `Api`, in `src/Shop` with the workstead, and in the root with the whole repository. See [structure](structure.md#how-the-tool-sees-the-folders).
- **The commands ask** for everything that is missing.
- **Most commands need a terminal**, also the ones that do not ask. When the output goes to a file or a pipe, such as `mrepo list > list.txt`, they crash on Windows and lose most of the text on Linux.
- **In CI/CD use only `build`, `run`, `trigger …`, and `release` and `release tag` with `--yes` or `--dry-run`.** `build` asks too, when the item has no [script](building.md#scripts) and no [`Directory.Build.proj`](building.md#traversal-files), so prepare one of them first.
- **Some commands have a short name**, written below their heading: `mrepo b -t` is `mrepo build --test`.
- `mrepo --help` lists the commands, `mrepo <command> --help` shows the options, and `mrepo --version` the version of the tool.
- `mrepo new`, `mrepo show`, `mrepo update` and `mrepo fix` work without the second word too. `new` picks what makes sense in the current folder: a repository, a workstead or a project. The others ask.

## Explore

### `info`

Short name `i`. Shows the path and the version of the current item, and which `version.json` and `Directory.Packages.props` files apply to it. For a project it also lists the referenced projects and packages.

### `list`

Short name `l`. Shows the worksteads and projects in the current item.

| Option | |
| -- | -- |
| `-w`, `--worksteads` | The worksteads of the whole repository, from any folder |
| `-t`, `--tree` | The whole structure below the current item, as a tree with versions |

### `explain`

```bash
mrepo explain Directory.Build.props
```

Short name `e`. Explains files and folders that a mono-repository usually has: `src`, `docs`, `test`, `mrepo.json`, `version.json`, `global.json`, `nuget.config`, `stylecop.json`, `.editorconfig`, `.gitattributes`, `.gitignore`, `.vsconfig` and the `Directory.Build.*` files. It looks only at the name.

## Create

The commands start with `new`, or `n`.

### `new repository`

Short name `new repo`. Creates the files of a mono-repository in the current folder. It asks about packages, versioning, builds, CommitLint and coding standards, see [getting started](getting-started.md#2-create-the-mono-repository). It does not run git, it only prints the commands.

In a folder with files it asks once more, because it replaces the files with the same names.

It needs some help in two cases: [on Linux and macOS](getting-started.md#linux-and-macos) some files get a wrong name, and without StyleCop it crashes when the folder `src` does not exist yet.

### `new workstead`

```bash
mrepo new workstead Shop
```

Creates the folder `src/Shop` with a [`Directory.Build.proj`](building.md#traversal-files). In a workstead it creates another one inside.

| It asks | When |
| -- | -- |
| for the name | it is not in the command |
| if you want a separate [`Directory.Packages.props`](dependency-management.md#versions-for-a-part-of-the-repository) | the feature `packages` is on |
| if you want a separate [`version.json`](versioning.md), then for the first version, and if it is hierarchical | the feature `git-version` is on |

In the name, everything except letters, digits, `_` and `.` is replaced by `_`.

### `new project`

```bash
mrepo new project Api
```

Creates a .NET library in `Api/src` and a test project in `Api/test`, in the current workstead. In the root it asks for the workstead first.

| It asks | When |
| -- | -- |
| for the name | it is not in the command |
| for the test framework, or `none` | a feature `tests-…` is on |
| if the project has its own version, and which one | the feature `git-version` is on |

The names, the namespace and the .NET version can be changed in [mrepo.json](mrepo-json.md#custom-properties). Next steps are in [unit testing](good-habits.md#unit-testing).

## Build and run

### `build`

```bash
mrepo build --clean --build --test
```

Short name `b`. Works with the current item, see [building](building.md) for what exactly runs.

| Option | |
| -- | -- |
| `-c`, `--clean` | Clean |
| `-r`, `--restore` | Restore the packages |
| `-b`, `--build` | Build. This is the default when no other operation is there |
| `-t`, `--test` | Run the tests |
| `-p`, `--pack` | Create the NuGet packages |
| `-x`, `--run` | Start the project, or the startup project |
| `-l`, `--profile <name>` | Use the scripts and files of a [profile](building.md#profiles) |
| `--path <path>` | Another item than the current one, as a path from the root. A wrong path is ignored and the current item is built |

You can combine several options. They always run in the order of this table. There is no way to pass other options to `dotnet`, use a script for that.

### `run`

```bash
mrepo run deploy -Target test
```

Short name `x`. Runs a [script](building.md#scripts) with arguments. Without a name it lists the scripts for the current folder and ends with exit code 2.

## Packages

See [dependency management](dependency-management.md) for how these commands are used, and what to look out for.

### `new package` and `update package`

```bash
mrepo new package Serilog 4.2.0
mrepo update package Serilog 4.3.0
```

Write the version to `Directory.Packages.props`. Without a version they offer the ones on nuget.org, and `update package` without an id offers the packages. They do not change any project.

| Option | |
| -- | -- |
| `-p`, `--prerelease` | Offer prerelease versions too |
| `-m`, `--move` | Only for `update package`. Should move the version to another file, but it can lose it. Do not use it |

### `fix packages`

Moves the versions from the projects at and below the current folder to `Directory.Packages.props`. It asks nothing, so commit your changes before you run it.

### `show packages`

Short name `s packages`, the same for the other `show` commands. Lists the packages with a central version for the current item.

### `show usages`

Shows the projects that reference the current one. It works only in a project.

| Option | |
| -- | -- |
| `-s`, `--search <path>` | Search a folder, also outside of the repository, for files that use the package of the project |
| `-p`, `--as-package` | Also look for projects that use it as a package. Today it shows every project for which the package has a central version, not only the ones that use it |

### `show dependency-tree`

Shows the projects below the current folder and what they reference.

| Option | |
| -- | -- |
| `-p`, `--packages` | Add packages. Today they are all packages with a central version, and only for projects that reference another project |

## Version and release

### `show versions`

Shows the version from `version.json`, and the calculated versions of the package and the assembly.

### `new version`

```bash
mrepo new version 1.0.0
```

Creates `version.json` for the current item, which can then be [released on its own](releasing.md#what-is-released). It needs a `version.json` in the root: when there is none, [write that one by hand](versioning.md#global-version-settings-for-entire-mono-repository) first.

The command asks if you want a separate version file, for the version when it is not in the command, and if the version is [hierarchical](versioning.md#synchronized-version-for-all-projects-under-a-workstead).

### `update version`

```bash
mrepo update version 2.0.0-beta.1
```

Short name `u version`. Changes the version in the `version.json` that applies to the current item. Without a version it offers the next one, from the commits since the last change of the file. It always asks before it changes the file.

A release does not need it, `mrepo release` changes the file itself. It also [does not look at the version in the file](releasing.md#how-the-version-is-calculated).

### `release`

```bash
mrepo release          # asks, and prepares the release in a branch
mrepo release --yes    # asks nothing, releases and pushes
```

Short name `r`. Prepares the release of the current item: the version, the release notes, a branch and a commit. The whole process is described in [releasing](releasing.md).

| Option | |
| -- | -- |
| `-y`, `--yes` | Ask nothing, and release. When something is missing or wrong, stop before the first change |
| `-n`, `--dry-run` | Ask nothing. Check everything and show the release, but change nothing |
| `--version <version>` | Release this version. Works with questions too |
| `--publish <how>` | Without questions: `push` the commit and the tag, the default, open a pull request (`pr`), or only create a local `branch` |
| `--remote <name>` | Without questions: the remote, `origin` by default |

See [release from a pipeline](releasing.md#release-from-a-pipeline) for the checks, the sign-in and examples.

### `release tag`

Creates the git tag for the last release commit, [after it is merged](releasing.md#3-tag-the-release). It is a required step. Without an option it does not push the tag.

| Argument or option | |
| -- | -- |
| `<tag>` | Without questions: the release to tag, such as `Shop/v.1.1.0`, instead of the last one |
| `-y`, `--yes` | Ask nothing. Create the tag and push it |
| `-n`, `--dry-run` | Ask nothing. Show the tag, but change nothing |
| `--remote <name>` | Without questions: the remote, `origin` by default |

## CI/CD

See [triggers](triggers.md).

### `trigger plan`

Shows which events start for the commits, and why. Nothing runs.

| Option | |
| -- | -- |
| `-b`, `--base <revision>` | Compare with this commit, branch or tag instead of the default branch |
| `-e`, `--explain` | Also list every affected item with its reasons, and the changed files |
| `-j`, `--json <file>` | Write the plan to a JSON file |
| `-m`, `--markdown <file>` | Write the plan to a Markdown file |
| `-c`, `--context <name>` | Where the range of commits comes from: `Local`, `GitHub`, or `Auto`, the default |

### `trigger history`

```bash
mrepo trigger history v1.0..main --html history.html
```

Shows [what past commits should have started](triggers.md#look-back), and why. Nothing runs. Without a range it takes the commits that the default branch does not have yet, or the last 50 commits of the default branch itself.

| Option | |
| -- | -- |
| `--as <kind>` | Take the commits as `push`, the default, or as `pull-request` |
| `--branch <name>` | The branch of the push |
| `--source <name>`, `--target <name>` | The branches of the pull request |
| `--as-one` | Take the whole range as one push or pull request, not commit by commit |
| `-i`, `--item <path>` | Only the commits that affected this item |
| `-e`, `--event <name>` | Only the commits that started this event |
| `-x`, `--explain` | Show the whole plan of every commit |
| `-j`, `--json <file>` | Write the history to a JSON file |
| `--html <file>` | Write the history to a page for a browser |

### `trigger run`

```bash
mrepo trigger run --event verify --item src/Shop
```

Runs the script of one event of the plan.

| Option | |
| -- | -- |
| `-e`, `--event <name>` | The name of the event |
| `-i`, `--item <path>` | The item that declares the event |
| `-p`, `--plan <file>` | The JSON file of a plan. Without it the plan is created again |
| `-b`, `--base <revision>`, `-c`, `--context <name>` | The same as for `trigger plan` |

## Exit codes

| Code | Meaning |
| -- | -- |
| `0` | Done |
| `1` | The tool crashed |
| `2` | Wrong input: an unknown script, a package that is not on nuget.org, a mistake in `mrepo.json`, a release without questions that cannot go on |
| `3` | Wrong place: outside of a mono-repository, a branch that cannot be released, nothing to build |
| `40` | You ended the command by an answer, or with Ctrl+C: `trigger history`, or a release without questions |
| `42` | Nothing to do, for example `mrepo release` has found no changes, or the release already has its tag |
| `-1` | The command or an option is not known, or the value of an option is missing or wrong. It is `255` on Linux and macOS |

`build`, `run` and `trigger run` end with the exit code of the script when it fails, which can be any number.

After a crash, `Total mayhem, the tool is broken!`, the reason is on the last line, and the path of the log file is above it.

## The published version

The newest version on NuGet is `1.2.0-g946c3335e0` from March 2024. This documentation describes the code in the `main` branch. The published version differs in this:

- It needs the .NET 8 runtime, and creates projects for .NET 8 and test projects for .NET 6. Change `TargetFramework` in the test project to `net8.0`, otherwise the tests need the .NET 6 runtime and cannot reference the tested project.
- **`build` and `run` work only on Windows.** On Linux and macOS they crash, because the tool starts the program `powershell`.
- There are no `trigger` commands.
- `new project` does not offer TUnit, and `dotnetVersion` in `mrepo.json` is ignored.

Versions and releases:

- `new version 1.0.0` ignores the version in the command and writes `0.1-alpha` without a question. Run `mrepo new version`, then it asks for the version.
- `update version 2.0.0` ignores the version in the command too, but it asks for it. In the root it does not count the commits, and offers the current version.
- **`release` and `release tag` have no options**, so they cannot run in a pipeline. Without changes `release` ends with `40`, not with `42`.
- `release tag` crashes when the message of the release commit ends with the number of a pull request, such as `(#12)`, or has another text. Remove the number before you confirm a squash. It looks only into the last 200 commits, and after a merge commit it can find an older release and say `There is nothing to tag`. In both cases tag the commit [by hand](releasing.md#a-release-has-no-tag), and not with `mrepo release tag`.
- `release` writes a version with two parts to `version.json`, such as `0.1` for `0.1.1`, and then the packages do not have the version of the tag. Type the version with three parts with `change version` in every release. When the file already has two parts, correct it by hand and commit it before the release.
- `release` does not offer the [final version](releasing.md#prerelease-versions) after a prerelease. After `2.0.0-beta.1` it offers `2.0.1-beta.1` for a fix. Pick `change version` and type `2.0.0`. When nothing has changed since the beta, it ends with `No changes has been detected`: commit a change in the folder of the item first, for the root in `src`. The notes have only the changes since the last beta.
- `release` counts a [prerelease of another branch](releasing.md#a-prerelease-of-another-branch) too. After `2.0.0-beta.1` in the branch `next` it offers `2.0.1-beta.1` for a fix on `main`. Pick `change version` and type `1.0.4`, not `2.0.0`. The changes from before the start of `next` are missing in the notes, so add them by hand.
- `release` can list changes that have already been released, and offer a wrong version, after the merge of a branch that started more than 100 commits before the last release. Rebase old branches before the merge, and check the notes in the preview.
- `release` stops reading after about 1,000 [unknown changes](commit-messages.md#unknown-changes). A breaking change behind them is not in the notes, and the offered version can be too low.

Scripts and errors:

- A script does not stop at a failure. It ends with `0` when its last command succeeds, also when an earlier one failed, and with `1` when the last program fails. In a script with several commands, write `if ($LASTEXITCODE) { exit 1 }` after each program.
- `repo/shell` in `mrepo.json` does not work: with `bash`, `pwsh` or `cmd` no script runs. Leave it out.
- After a crash the reason is only in the log file.
- A mistake in `mrepo.json` ends with exit code `1`, without the place of the mistake. An item defined twice is not reported.

### Install the newest code

Build the tool from the repository and install your own package:

```bash
git clone https://github.com/akobr/mono.me.git
dotnet pack mono.me/src/Monorepo/Cli/src -o mrepo-package
dotnet tool uninstall 42.Monorepo.Cli --global      # when the published version is installed
dotnet tool install 42.Monorepo.Cli --global --prerelease --source ./mrepo-package
mrepo --version
```

It prints a version such as `1.1.36`. The number is lower than the published `1.2.0`, but the code is newer.
