# Build system

`mrepo build` builds the part of the repository in which you are. The work is done by tools you know: for .NET it calls the **dotnet CLI** with MSBuild, and any other technology is connected by **scripts**.

```bash
cd src/Shop
mrepo build                       # build the workstead with all its projects
mrepo build --test                # run its tests
mrepo build --clean --build --pack
cd Api
mrepo build --run                 # start the project
```

The operations always run in the order clean, restore, build, test, pack and run, and the first one that fails stops the rest. All options are in the [list of commands](mrepo-cli.md#build).

> In the root, `mrepo build` does not work without a script for it: it ends with the error `MSB1009`, or with exit code 3 when the feature `build-traversal` is off. Build the whole repository with `dotnet build src`. It needs the file `src/Directory.Build.proj`, which `mrepo new repository` creates.

## What runs

For each operation the tool takes the first thing that exists:

1. **A script** with the name of the operation, such as `build` or `test`: from the item, then from the items above it, then from `repo/scripts` in [mrepo.json](mrepo-json.md#repo), then from `.mrepo/scripts`.
2. **A traversal file** in the folder, when the feature `build-traversal` is on: `Directory.Test.proj` for the tests, or `Directory.Build.proj` for every operation.
3. **A script of the type** of the item, from `types` in [mrepo.json](mrepo-json.md#types). Projects are usually built by these.
4. Otherwise it offers to create `Directory.Build.proj`, or ends with exit code 3.

A script of a workstead is used for all projects below it as well, instead of the scripts of their type. It runs in the folder of the project, so write it for both places, or give it another name.

## Traversal files

`Directory.Build.proj` is a list of projects that are built together. A workstead created by `mrepo new workstead` has one with all projects below it. What is inside is described in [good habits](good-habits.md#separate-human-and-machine-view).

With the runner Microsoft.Testing.Platform in `global.json`, `mrepo build --test` does not work with these files, see [unit testing](good-habits.md#unit-testing).

### Profiles

A profile is another way to do the same operation, for example a set of projects for a nightly build:

```bash
mrepo build --test --profile nightly
```

The tool then looks for the script `test-nightly`, and for the files `Directory.Test.nightly.proj` and `Directory.Build.nightly.proj`. The ones without the profile are not used.

In a second traversal file in the same folder, write the pattern `**\*.csproj` instead of `**\*.*?proj`. Otherwise the two files list each other, and every build ends with the error `MSB4006`. `dotnet build` then needs the name of the file too, such as `dotnet build src/Shop/Directory.Build.proj`.

Check the name of the profile: when nothing is found for a build, the tool offers to create `Directory.Build.proj`, and `y` **replaces** the one you already have.

## Run a project

`mrepo build --run` starts the current project. In a workstead or in the root it starts the project from the property [`startupProject`](mrepo-json.md#custom-properties), and ends with exit code 3 when there is none.

When the project has a script `run`, its own or one from above, this script runs instead, in the folder of the project.

> The script `run` that `mrepo new repository` writes to `mrepo.json` does not work: `Couldn't find a project to run`. Change `dotnet run src` to `dotnet run --project src`. Deleting the line works too, but only when the path of the repository has no space.

## Scripts

Define a script in [mrepo.json](mrepo-json.md), for the whole repository or for an item:

```json
{
  "repo": {
    "scripts": { "changes": "git log --oneline -10 -- ." }
  },
  "items": [
    { "path": "src/Shop/Web", "scripts": { "build": "npm run build", "start": "npm run dev" } }
  ]
}
```

A longer one is a file in `.mrepo/scripts`: `.mrepo/scripts/deploy.ps1` is the script `deploy`. Run a script by its name:

```bash
mrepo run                         # list the scripts for the current folder
mrepo run start
mrepo run deploy -Target test
```

- A script is available in its item and everywhere below it. The nearest definition of a name wins.
- It always runs in the folder of the current item, also when it is defined above it.
- Everything after the name is added to the end of the script. An argument with a space needs two pairs of quotes: `"'two words'"`.
- `mrepo run` does not know the scripts of `types`. Only `mrepo build` and the [events](triggers.md#an-event) in CI/CD use them.

### Shell

- Scripts run in **PowerShell**: Windows PowerShell (`powershell`) on Windows, PowerShell 7 (`pwsh`) elsewhere. Another shell for all scripts is set by `repo/shell`: `pwsh`, `bash`, `sh` or `cmd`.
- The exit code of a script is the exit code of `mrepo`. A PowerShell script ends at the first failing cmdlet, and otherwise returns the exit code of the last program it ran; `bash` and `sh` end at the first failing command. When a PowerShell script handles the failure of a program itself, or the program returns another code than 0 for a success (`robocopy`), end it with `$global:LASTEXITCODE = 0`.
- A file in `.mrepo/scripts` is a PowerShell script (`.ps1`), so it needs PowerShell as the shell.
- In Windows PowerShell a program also ends the script when it writes an error message that the script redirects (`2>&1`, `2>$null`), even when it succeeds. Write `$ErrorActionPreference = 'Continue'` before such a line, or use `pwsh`.
- On Windows `bash` is the one of WSL, when that is installed, and it gets no `MREPO_*` variables. Set the path of Git Bash instead, such as `C:/Program Files/Git/bin/bash.exe`. For a repository that is built on several systems, `pwsh` is the shell that is the same everywhere.

### Variables

Each script gets these environment variables:

| Variable | Value | Example |
| -- | -- | -- |
| `MREPO_PATH` | The folder of the item | `C:\work\hello\src\Shop\Api` |
| `MREPO_PATH_RELATIVE` | The same from the root | `src\Shop\Api` |
| `MREPO_PATH_REPO` | The root of the repository | `C:\work\hello` |
| `MREPO_PATH_ARTIFACTS` | The folder for packages | `C:\work\hello\.artifacts` |
| `MREPO_PROJECT_PATH` | The project file, only in a project | `C:\work\hello\src\Shop\Api\src\Api.csproj` |
| `MREPO_NAME` | The name of the folder | `Api` |
| `MREPO_FULL_NAME` | The full name | `Shop.Api` |
| `MREPO_WORKSTEAD_NAME` | The workstead directly in `src` | `Shop` |
| `MREPO_TYPE` | `Repository`, `TopWorkstead`, `Workstead`, `Project` or `Special` | `Project` |
| `MREPO_VERSION`, `MREPO_VERSION_PACKAGE` | The version of the package | `1.1.0` |
| `MREPO_VERSION_ASSEMBLY` | The version of the assembly | `1.1.0.0` |
| `MREPO_VERSION_INFO` | The version with the commit | `1.1.0+c6227ac43f` |

A script started by a trigger has [three more](triggers.md#the-script).

## Dependencies and CI/CD

- The dependencies between .NET projects are automatically handled by MSBuild.
- The dependencies between different platforms and incompatible projects can be explicitly defined in [mrepo.json](mrepo-json.md#items) as `items/dependencies`. They decide [which builds a commit starts](triggers.md#which-items-are-affected); `mrepo build` does not build them first.
- Builds in CI/CD are started by commits, see [triggers](triggers.md).
