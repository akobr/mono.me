# We ❤ mono-repository

This project is trying to tackle problems around [a mono-repository](https://en.wikipedia.org/wiki/Monorepo) and .NET technical stack, but not exclusively. The other goal is to put together useful tooling for a monorepo which is already out there and explain best practices which I recommend to use.

> New here? [Getting started](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/getting-started.md) goes from an empty folder to the first release. All guides are in [the documentation](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/README.md) on GitHub.

## Install

```powershell
dotnet tool install 42.Monorepo.Cli --global --prerelease
```

## Available commands

To see all available commands:

```powershell
mrepo
```

The full list of available commands, all options are [in the documentation](https://github.com/akobr/mono.me/blob/main/docs/Monorepo/mrepo-cli.md):

- exploring
  - `info`: show the current item, its version, packages and references
  - `list`: show the worksteads and projects
  - `explain`: explain a well-known file or folder of a mono-repository
- creating
  - `new repository`: create a mono-repository in the current folder
  - `new workstead`: create a workstead
  - `new project`: create a .NET project
- building
  - `build`: clean, restore, build, test, pack or run the current item
  - `run`: run a pre-configured script
- dependency management
  - `new package`: add the version of a package
  - `update package`: change the version of a package
  - `fix packages`: move the versions of packages out of the projects
  - `show packages`: show the packages with their versions
  - `show usages`: show which projects use the current one
  - `show dependency-tree`: show the references between projects
- versioning and releasing
  - `show versions`: show all forms of the current version
  - `new version [version]`: create a version definition file
  - `update version [version]`: change the version, to the given one or the next one by the git history
  - `release`: prepare a release with its notes
  - `release tag`: tag the release after the merge
- triggering builds in CI/CD
  - `trigger plan`: show which builds the commits start, and why
  - `trigger run`: run one of them
- `--help`: show the commands, or the options of one command
- `--version`: show the version of the tool
