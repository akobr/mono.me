# We ❤ mono-repository

> Monorepo ≠ monolith❗ It is possible to manage a large codebase or multiple projects in a centralized, standardized, and sustainable way.

This project tackles problems around [a mono-repository](https://en.wikipedia.org/wiki/Monorepo) and .NET technical stack, but not exclusively. The other goal is to put together ideas for mono repository tooling that are already out there and explain the best practices.

## Main benefits

- centralized dependency management
- intelligent versioning based only on git history
- flexible build system and custom scripting
- guided releasing with generated release notes
- CI/CD builds triggered by commits, only for what they affect
- transparent view and navigation through the codebase

## Start here

**[Getting started](getting-started.md)** goes from an empty folder to the first release.

Before you decide, read [why a mono-repo](why-monorepo.md) and [why centralized dependencies](why-centralized-dependencies.md).

## Guides

- [Structure](structure.md): worksteads and projects, and how the tool recognizes them
- [Dependency management](dependency-management.md): one place for the versions of packages
- [Building](building.md): build, test, pack and run any part, and custom scripts
- [Coding standards](coding-standards.md): the same rules for all projects
- [Commit messages](commit-messages.md): how to write them for versions and release notes
- [Versioning](versioning.md): versions counted from the git history
- [Releasing](releasing.md): from the changes to a tagged release with notes
- [Triggers for CI/CD](triggers.md): builds started by commits, only for what they affect
- [Good habits](good-habits.md)

## Reference

- [Commands](mrepo-cli.md) of the CLI tool, their options and exit codes
- [Configuration](mrepo-json.md) in `mrepo.json`
- [Feature list](features.md)
- [Road map](../42for.net/monorepo/road-map.md)

## mrepo toolset

The heart of the toolset is [a CLI application](mrepo-cli.md) served as dotnet tool under the command `mrepo`. This powerful command helps you to manage, create, and release everything inside a mono-repository.

## Configuration

Basic [configuration of a mono-repository](mrepo-json.md) is stored in the `mrepo.json` file in the repository's root. Longer custom scripts should be located in the folder `.mrepo/scripts`.
