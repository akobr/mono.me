# Versioning

I recommend to use [Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning) library for version control based on git history, where every single commit can be built and produce a unique version.

> This package adds precise, semver-compatible git commit information to every assembly, VSIX, NuGet and NPM package, and more. It implicitly supports all cloud build services and CI server software because it simply uses git itself and integrates naturally in MSBuild, gulp and other build scripts.

For needs of a mono-repository, I slightly [bend its functionality](https://github.com/akobr/Nerdbank.GitVersioning).

- possibility to specify inheritance behavior of path filters
  - an explicit behavior can be set by `pathFiltersInheritBehavior` property
- **hierarchical version**: the version in current directory structure is hierarchical and calculated independently per each sub-tree
  - must be explicitly set by `hierarchicalVersion` flag
  - When this option is enabled the functionality of path filters is ignored and version of each folder is affected only by its own content.

## Install manually

A repository created by `mrepo new repository` has the versioning in every project, nothing has to be installed. Elsewhere add the package to the root `Directory.Build.props`, and its version to [`Directory.Packages.props`](dependency-management.md):

```xml
<PackageReference Include="42.Monorepo.GitVersioning" PrivateAssets="all" />
```

When the repository does not use [central package versions](dependency-management.md#how-it-works), write the version into the same line, otherwise the build fails with `NU1015`: `Version="1.2.3"`.

## Version with two or three parts

The `version` in `version.json` has two or three parts and can end with a prerelease:

| Version | Patch number | Next fix | Next feature | Next breaking change |
| -- | -- | -- | -- | -- |
| `1.0` | counted by git from the number of commits | `1.0` | `1.1` | `2.0` |
| `1.0.3` | the one in the file | `1.0.4` | `1.1.0` | `2.0.0` |
| `1.0-beta.1` | counted by git from the number of commits | `1.0-beta.1` | `1.1` | `2.0` |
| `1.0.3-beta.1` | the one in the file | `1.0.4-beta.1` | `1.1.0` | `2.0.0` |

- `mrepo release` and `mrepo update version` offer the next version with as many parts as the file already has. Any other version can be typed instead, and it is written as it was typed.
- When the last release of the branch is a prerelease, `mrepo release` offers its [final version](releasing.md#prerelease-versions): `1.0` with `1.0-beta.1` in the file, and `1.0.3` with `1.0.3-beta.1`. The rows with a prerelease in the table are only for `mrepo update version`.
- The first release has nothing to count from, so `mrepo release` offers `0.1-alpha` for it, whatever the file holds.
- When the version in the file stays the same, a release and `mrepo update version` do not touch the file.
- A release always has three parts: with `1.0` in the file, the fix after the tag `v.1.0.3` is released as `v.1.0.4`. A tag with two parts, such as `v.1.0`, is read as `v.1.0.0`.
- Everything else, such as `2`, `v1.0` or `1.0.0.1`, is not a version for `mrepo`. Each number can be 2147483647 at most.

## Global version settings for entire mono-repository

To define one version for all unversioned projects or create shared configuration, e.g. cloud build settings, add `version.json` file to the root of the mono-repository.

```json
{
  "$schema": "https://raw.githubusercontent.com/AArnott/Nerdbank.GitVersioning/master/src/NerdBank.GitVersioning/version.schema.json",
  "version": "0.8-alpha",
  "publicReleaseRefSpec": [
    "^refs/heads/main$" // we release only out of main
  ],
  "cloudBuild": {
    "setVersionVariables": true,
    "buildNumber": {
      "enabled": true,
      "includeCommitId": {
        "when": "nonPublicReleaseOnly",
        "where": "buildMetadata"
      }
    }
  }
}
```

## Specific version for a concrete point

To specify an exact version for any project or an entire workstead just simply add minimal `version.json` file to it.

```json
{
  "version": "1.2",
  "inherit": true,
  "pathFilters": [ "." ]
}
```

The `pathFilters` is quite important because the default behavior of the versioning library is to calculate version height by all commits in entire repository. With the filter `.`, which is relative to the `version.json`, the version will be bumped when a commit was made within that subtree. For more information how to specify filters, please refer to the [original documentation](https://github.com/dotnet/Nerdbank.GitVersioning/blob/main/docfx/docs/path-filters.md).

> `inherit` takes the other settings from the version file above. Keep it: without the `publicReleaseRefSpec` of the root file, all packages get a suffix with the commit, such as `1.2.4-gbfd376d4ec`.

### A workstead with single version

In case of a single version for a project group or workstead:

- all projects have the same version
- any change/commit affects the version (*version of all projects*)

In some cases we want one exclusive version for all projects and any change means version update for all of them, they are strictly connected together and shared one specific version.

Second possibility is to synchronize version only on main milestones like major and minor versions. This is described in next section.

## Synchronized version for all projects under a workstead

If a single version for entire workstead is required but you still want to allow small changes between releases, in each project independently, please use `hierarchicalVersion`. This approach still defines one centralized version for all sub-projects, but at the same time independent changes are allowed. If the patch number is not in the file, then each change generates a new version independently in each folder subtree.

```json
{
  "version": "0.9-beta",
  "inherit": true,
  "hierarchicalVersion": true
}
```

## Examples of the versioning of a workstead

### A workstead with a simple version

A workstead with a single `version.json` file:

```json
{
  "version": "2.1",
  "inherit": true,
  "pathFilters": [ "." ]
}
```

The commit that adds the file is counted too:

- **ThanosProject** (2.1.1) *[workstead]*
  - version.json
  - **Console.Application** (2.1.1) *[project]*
  - **Web.Application** (2.1.1) *[project]*

after two new commits into the Console.Application:

- **ThanosProject** (2.1.3) *[workstead]*
  - version.json
  - **Console.Application** (2.1.3) *[project]*
  - **Web.Application** (2.1.3) *[project]*

> Any change in the entire workstead will affect version of all projects.

### A workstead with a synchronized version

A workstead with a single `version.json` file:

```json
{
  "version": "2.1",
  "inherit": true,
  "hierarchicalVersion": true
}
```

- **ThanosProject** (2.1.1) *[workstead]*
  - version.json
  - **Console.Application** (2.1.0) *[project]*
  - **Web.Application** (2.1.0) *[project]*

after two new commits into the Console.Application:

- **ThanosProject** (2.1.3) *[workstead]*
  - version.json
  - **Console.Application** (2.1.2) *[project]*
  - **Web.Application** (2.1.0) *[project]*

> Any change in any project affects only this project and the workstead above it, but the global update of the `version.json` affects the entire version of the workstead.
