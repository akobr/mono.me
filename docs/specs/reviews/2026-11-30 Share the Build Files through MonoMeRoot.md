# Share the Build Files through MonoMeRoot

## Overview

This change implements the spec [Share the Build Files with an Importing Repository through MonoMeRoot](../2026-11-30%20Share%20the%20Build%20Files%20with%20an%20Importing%20Repository%20through%20MonoMeRoot.md) (424-363) in one phase. The root `Directory.Build.props` now loads its three shared files from its own folder, `MonoMeRoot`, instead of `RepoRoot`. A repository that keeps mono.me as a submodule and imports the file with its own `RepoRoot` gets mono.me's StyleCop rules and package icon without copying them. Inside mono.me nothing changes.

## What Was Done

1. **`MonoMeRoot`.** `Directory.Build.props` sets `<MonoMeRoot>$(MSBuildThisFileDirectory)</MonoMeRoot>` right after `RepoRoot`. It has no condition, so an importing repository can't redirect it. A comment explains how the two roots differ.
2. **The shared files.** The `Compile` item of `src\.stylecop\GlobalStylecopSuppressions.cs`, the `AdditionalFiles` item of `stylecop.json` and the packed `None` item of `.asset\42logo-128.png` use `$(MonoMeRoot)`. The path style stays the same, so the item identities inside mono.me are unchanged.
3. **Unchanged.** `RepoRoot`, `ProjectRepoRelativePath`, `ProjectStructurePath`, `PackageOutputPath`, `PackageReadmeFile` with its packed item, and `RepositoryUrl`.
4. **Checks.**
   - Inside mono.me: `dotnet msbuild -getItem` on `src/Libraries/Utils/Async/src` gives the same three item identities before and after. `dotnet build` of that project and of `Storyteller/Abstractions.Access/src` succeed.
   - As an importing repository: a temporary outer folder had its own `Directory.Build.props` (a normal `RepoRoot` property, then the import), a `Directory.Packages.props` that imports mono.me's, and one packable project. It resolved `RepoRoot` to the outer folder and `MonoMeRoot` to mono.me, with `ProjectStructurePath` `Demo` and `stylecop.json` from mono.me. `dotnet pack` wrote `Demo.1.0.0.nupkg` into the outer `.artifacts` with the icon. Git versioning was off there, because the folder was not a repository.
5. **Docs.**
   - `docs/Monorepo/good-habits.md` describes the two roots and how an outer repository imports the props, and warns not to pass `RepoRoot` as a global property.
   - The `Directory.Build.props` line of `CLAUDE.md` names `MonoMeRoot`.
