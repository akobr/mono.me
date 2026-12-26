# CLI interface

Install the tool:

```powershell
dotnet tool install 42.Monorepo.Cli --global --prerelease
```

## Commands

To see all available commands:

```powershell
mrepo
```

The full list of available commands:

- exploring
  - `info`: display information of current location
  - `list`: show a list of items in current location or for entire mono-repo
- creating
  - `new workstead`: create a new workstead
  - `new project`: create a new project
  - `new repository`: initiate a new mono repository
- building
  - `build`: build, clear, restore, test, pack or run current location
- versioning
  - `show versions`: show details about all versions of a current location
  - `new version [version]`: create a new version definition file, with the given version or the one you type
  - `update version [version]`: update a version specified in version.json, to the given version or the next one by the git history
- releasing
  - `release`: prepare a release for current location
  - `release tag`: prepare a release tag from the last release commit
- dependency management
  - `new package`: add new package to current location
  - `update package`: change version of a package in current location
  - `fix packages`: fix all hardcoded versions in current project
  - `show packages`: show all available packages in current location
  - `show usages`: show usages of current project
  - `show dependency-tree`: show full dependency tree of current location
- executing
  - `run`: run any pre-configured command/script
- [triggering builds in CI/CD](triggers.md)
  - `trigger plan`: show which events start for the commits, and why; nothing runs
    - `--base <revision>`: compare with this commit or branch instead of the default branch
    - `--explain`: also list every affected item with its reasons, and the changed files
    - `--json <file>`, `--markdown <file>`: write the plan into a file
  - `trigger run --event <name> --item <path>`: run the script of one event of the plan
    - `--plan <file>`: use the JSON file of a plan instead of creating it again
- learning
  - `explain`: display explanation of an item inside a mono-repo
  - `--help`: display list of all available commands
  - `--version`: show current version of the tool
