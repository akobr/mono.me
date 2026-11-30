# Share the Build Files with an Importing Repository through MonoMeRoot

Linear: [424-363](https://linear.app/424fun/issue/424-363/share-monomes-build-files-with-an-importing-repository-through). Line numbers refer to `c84ffe881`.

## Problem

Another repository can build on mono.me by keeping it as a git submodule and importing its root `Directory.Build.props` from its own. For its own projects, that repository sets `RepoRoot` to its root before the import. It has to, because `ProjectStructurePath`, `PackageOutputPath` and the docs `package-readme.md` are computed from `RepoRoot`.

The same file also loads three files that are not per repository: the StyleCop settings, the global StyleCop suppressions and the package icon. They are also loaded from `$(RepoRoot)`, so the importing repository must keep copies of them, and the copies drift from mono.me's rules.

## Current State

`Directory.Build.props`:

- line 4: `RepoRoot` defaults to `$(MSBuildThisFileDirectory)` unless it is already set and ends with a slash.
- lines 7–9: `ProjectRepoRelativePath` and `ProjectStructurePath` are computed from `RepoRoot`. These are per repository.
- line 14: `PackageOutputPath` is `$(RepoRoot)\.artifacts`. Per repository.
- lines 16 and 38: `package-readme.md` from `$(RepoRoot)\docs\$(ProjectStructurePath)\`. Per repository.
- lines 32–33: `$(RepoRoot)\src\.stylecop\GlobalStylecopSuppressions.cs` (`Compile`) and `$(RepoRoot)\stylecop.json` (`AdditionalFiles`). Shared.
- line 39: `$(RepoRoot)\.asset\42logo-128.png` (the `PackageIcon`). Shared.

No other MSBuild file of the repository uses `RepoRoot`.

## Proposed Changes

1. **A new property, `MonoMeRoot`.** It is always `$(MSBuildThisFileDirectory)`, the folder of mono.me's root `Directory.Build.props`, whoever imports it. It is set without a condition, so an importing repository can't point it anywhere else. Within mono.me it equals `RepoRoot`.
2. **The shared files come from `MonoMeRoot`:** the StyleCop suppressions, `stylecop.json` and the package icon `42logo-128.png`.
3. **Unchanged:** `RepoRoot` and everything per repository (`ProjectRepoRelativePath`, `ProjectStructurePath`, `PackageOutputPath`, `PackageReadmeFile`, `RepositoryUrl`).
4. **Check:** every project of mono.me evaluates the same items as before. Both properties resolve to the same folder, so `dotnet msbuild -getProperty` and a `dotnet build` of a project with StyleCop and of a packable project (`dotnet pack`) behave as before.
5. **Docs:**
   - `docs/Monorepo/good-habits.md`: a short note on the two roots and how an outer repository imports the file.
   - `CLAUDE.md`: name `MonoMeRoot` in the repository structure line of `Directory.Build.props`.
