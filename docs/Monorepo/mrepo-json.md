# Configuration of the mono-repository

The file `mrepo.json` in the root of the git repository makes it a mono-repository for the tool. It says how scripts, releases, triggers and new projects work.

Three other things have their own files: versions are in [`version.json`](versioning.md), versions of packages in [`Directory.Packages.props`](dependency-management.md), and longer scripts in [`.mrepo/scripts`](building.md).

## Example

```json
{
  "repo": {
    "name": "mono.me",
    "description": "My personal mono-repository with most of my projects.",
    "prefix": "Company", // Company.Shop.Api is the assembly of a new project Api in the workstead Shop
    "features": [ "git-version", "packages", "build-traversal", "tests-xunit" ],
    "scripts": {
      "hello": "echo 'Hello from every folder!'"
    }
  },
  "release": {
    "branches": [ "^refs/heads/main$" ],
    "changes": {
      "major": [],
      "minor": [ "feat" ],
      "patch": [ "fix", "perf", "refactor" ],
      "harmless": [ "style", "test", "build", "ci", "docs", "chore" ]
    },
    "issueUrlTemplate": "https://github.com/me/mono.me/issues/{0}"
  },
  // which commits start which builds, see triggers.md
  "triggers": {
    "ignore": [ "**/*.md" ],
    "events": {
      "verify": {
        "stage": 1,
        "on": [ { "pullRequest": {} }, { "push": { "branches": [ "main" ] } } ]
      }
    }
  },
  "types": {
    // for every project which does not say something else
    "dotnet-project": {
      "custom": { "dotnetVersion": 10 },
      "scripts": {
        "build": "dotnet build src",
        "test": "dotnet test test"
      }
    }
  },
  "items": [
    {
      "path": "src/Shop",
      "name": "Shop",
      "description": "Everything around our e-shop.",
      "custom": { "startupProject": "src/Shop/Web" },
      "scripts": { "verify": "dotnet test Directory.Build.proj" },
      "events": { "verify": {} }
    }
  ]
}
```

Nothing in the file is required, `{}` is valid too. Comments and trailing commas are allowed.

## `repo`

| Property | Meaning | Default |
| -- | -- | -- |
| `name`, `description` | Only for the reader of the file. `mrepo info` shows the name of the folder | |
| `prefix` | The first part of the assembly name and the namespace in a **new** project, such as `Company.Shop.Api`. Projects which already exist do not change | none |
| `features` | What the repository uses, see [features](#features) | none |
| `scripts` | Scripts for every folder, name and command. Run them with `mrepo run <name>` | none |
| `shell` | The shell of all scripts: `powershell`, `pwsh`, `bash`, `sh`, `cmd`, or a full path. See [building](building.md) | `powershell` on Windows, `pwsh` elsewhere |
| `folders` | Nothing. `mrepo new repository` writes it, but the tool always uses `src` and `docs` | |

A name of a script cannot contain a colon: `test:unit` is ignored without a message.

### Features

`mrepo new repository` writes the features by your answers. In an existing repository they change only this:

| Feature | What it switches on |
| -- | -- |
| `build-traversal` | `mrepo build` uses the files `Directory.Build.proj`, see [building](building.md) |
| `packages` | `mrepo new workstead` offers a `Directory.Packages.props` of its own. The commands for packages work without the feature |
| `git-version` | `mrepo new workstead` and `mrepo new project` offer a `version.json` of their own. Versions are calculated without the feature too |
| `tests-tunit`, `tests-xunit`, `tests-nunit` | `mrepo new project` offers the framework. Without any of them, it creates no test project |
| `stylecop`, `sonar` | Nothing later. Only `mrepo new repository` uses them, see [coding standards](coding-standards.md) |
| `iac-pulumi` | Nothing yet, it is planned |

## `release`

| Property | Meaning | Default |
| -- | -- | -- |
| `branches` | Regular expressions of the branches from which you release. They are compared with the full name, such as `refs/heads/main`. Write `^` and `$`, because `main` alone also matches `feature/domain-main` | none: `mrepo release` asks on every branch if you want to go on. `mrepo release --yes` and `mrepo release tag` work on none |
| `changes` | Which types of commits make which change: the lists `major`, `minor`, `patch` and `harmless`. A type that is in no list is an [unknown change](commit-messages.md#unknown-changes) | none, every commit is an unknown change |
| `issueUrlTemplate` | The address of an issue, `{0}` is replaced by its id. With it the [issues in commit messages](commit-messages.md#links-to-issues) become links in the release notes. Another placeholder than `{0}` crashes the release | none |
| `createReleaseBranch` | Only if the preview of `mrepo release` shows the line `Branch: …`. The tool asks about the branch in any case | `false` |

- The types are compared with their letter case: `Feat` is not `feat`.
- A breaking change is always `major`, whatever list its type is in. Fill the list `major` only when you have a special type for it.
- The whole process is described in [releasing](releasing.md).

## `items`

An item is the repository, a workstead or a project. The tool finds them [by the folders](structure.md#how-the-tool-sees-the-folders), so you add an entry only when you want to configure something.

| Property | Meaning |
| -- | -- |
| `path` | The folder from the root, such as `src/Shop/Api`. The path `.` is the repository. A folder outside of `src` becomes an item by its entry |
| `name`, `description` | Shown by `mrepo info` in the item |
| `type` | The name of an entry in [`types`](#types), instead of the default one |
| `scripts` | Scripts for the item **and everything below it**. The nearest definition of a name wins |
| `custom` | [Custom properties](#custom-properties), only for the item itself |
| `dependencies` | What the item needs and no project file says, see [triggers](triggers.md#a-declaration) |
| `events` | Which builds a change starts, see [triggers](triggers.md#an-event) |
| `exclude` | `[ "version" ]` or `[ "release" ]` adds a note to `mrepo info`. **It excludes nothing**: the version is still calculated and the item can still be released |

## `types`

A type holds scripts and custom properties for many items at once. Every item has exactly one:

| Type | Used for |
| -- | -- |
| `dotnet-project` | Every project without its own `type` |
| `dotnet-workstead` | Every workstead without its own `type`. For a workstead directly in `src` only the custom properties count, not the scripts |
| `special` | Every item outside of `src` without its own `type` |
| any other name | Items with this `type`. It replaces the default type, nothing is taken from it |

| Property | Meaning |
| -- | -- |
| `scripts` | The scripts of [`mrepo build`](building.md) and of [events](triggers.md#an-event), when the item and everything above it has none. `mrepo run` does not know them |
| `custom` | [Custom properties](#custom-properties) of every item of the type |
| `events` | See [triggers](triggers.md#an-event) |

These are the usual scripts of .NET projects:

```json
"dotnet-project": {
  "scripts": {
    "clean": "dotnet clean src",
    "restore": "dotnet restore src",
    "build": "dotnet build src",
    "test": "dotnet test test",
    "pack": "dotnet pack src"
  }
}
```

The script `run` that `mrepo new repository` writes, `dotnet run src`, does not work: change it to `dotnet run --project src`. Without this script, `mrepo build --run` starts the project itself, but that fails when the path of the repository has a space.

## Custom properties

| Property | For | Meaning | Default |
| -- | -- | -- | -- |
| `isSuppressed` | workstead | Leaves the name of the workstead out of the assembly name and the namespace of new projects. Good for a folder that only groups things, such as `Libraries` | `false` |
| `startupProject` | workstead, repository | The project that `mrepo build --run` starts, as a path from the root: `src/Shop/Web` | none |
| `dotnetVersion` | project | The target framework of new projects, a whole number: `10` | `10` |
| `useFullProjectName` | project | New projects get the full name for the folder and the file, such as `Company.Shop.Api/src/Company.Shop.Api.csproj` | `false` |
| `filePattern` | | Nothing. A project file is always `*.*?proj` | |

- The names are compared with their letter case.
- **The value of the type wins over the one of the item.** Put a value into the type only when no item needs another one.
- `dotnetVersion` and `useFullProjectName` count when the project is created, so put them into `types/dotnet-project/custom`.
- `mrepo new repository` writes `useFullProjectNames`, with an `s` at the end. This name has no effect, correct it when you need the option.

## `triggers`

Which commits start which builds in CI/CD. It has [its own guide](triggers.md#configuration).

## Mistakes in the file

| Mistake | What happens |
| -- | -- |
| Not a valid JSON, a key or an item defined twice | Every command ends with exit code 2 and says where the problem is |
| An unknown key, a text instead of a list | It is ignored without a message. Only `mrepo trigger plan` and `mrepo trigger run` report it, and only in `triggers`, `events`, `scripts` and `dependencies` |
| A list instead of a text in `repo` or `release`, such as `"prefix": [ "Company" ]`, or another value than `true` or `false` in `createReleaseBranch` | Every command ends with `the application failed to initialize` and exit code 1. The message does not say which key is wrong |
| A regular expression that is not valid in `release/branches` | `mrepo release` and `mrepo release tag` crash |

When a setting seems to do nothing, check its name and its place first.
