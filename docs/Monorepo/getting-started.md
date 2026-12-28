# Getting started

From an empty folder to the first release. The example creates a mono-repository with the workstead `Shop`, which has one project, `Api`, and releases it as version `0.1.0`.

## 1. Install the tool

You need [git](https://git-scm.com/) and the [.NET 10 SDK](https://dotnet.microsoft.com/download). On Linux and macOS, `mrepo` runs its builds in [PowerShell 7](https://learn.microsoft.com/en-us/powershell/scripting/install/installing-powershell), or in bash [with one setting](#linux-and-macos).

```bash
dotnet tool install 42.Monorepo.Cli --global --prerelease
mrepo --version
```

> The newest published version is `1.2.0-g946c3335e0`. It needs the .NET 8 runtime as well, and it can build only on Windows. This documentation describes the code in the `main` branch, which is newer. The differences are [listed with the commands](mrepo-cli.md#the-published-version). On Linux and macOS, [install the newest code](mrepo-cli.md#install-the-newest-code) instead.

## 2. Create the mono-repository

```bash
mkdir hello
cd hello
mrepo new repository
```

The tool explains each decision and asks. For the first try, confirm everything: answer `y` where there is no default, press Enter elsewhere.

| Question | What it adds |
| -- | -- |
| Central package version management | `Directory.Packages.props`, one place for the versions of all packages, see [dependency management](dependency-management.md) |
| Versioning system | `version.json`, versions counted from the git history, see [versioning](versioning.md) |
| `Directory.Build.proj` with each workstead | A build of any folder with one command, see [building](building.md) |
| CommitLint | Nothing, the tool only prints how to install it. See [commit messages](commit-messages.md#check-the-messages) |
| Coding standards | StyleCop and Sonar analyzers for every project, see [coding standards](coding-standards.md). Without StyleCop, create the folder `src` before you start the command, otherwise the tool crashes at the end |

Two generated files need a small correction before you go on.

**`mrepo.json`** needs two changes. Add `chore` to the harmless types, otherwise the commits `chore: …` are unknown changes in your releases:

```json
"harmless": [ "chore", "style", "test", …
```

Leave the rest of the line as it is. Then correct the script `run`, otherwise `mrepo build --run` cannot start a project:

```json
"run": "dotnet run --project src",
```

**`Directory.Packages.props`**: add the version of `FluentAssertions`, because every new test project uses it. The version `7.2.2` is the last one with a free license for all uses. The command needs a git repository, so create it first:

```bash
git init -b main
mrepo new package FluentAssertions 7.2.2
```

On Linux and macOS continue with the next part, then commit everything:

```bash
git add .
git commit -m "chore: init the mono-repo"
```

### Linux and macOS

On these systems the tool writes the files of `src` with a backslash in the name, into the root. Move them to the right place:

```bash
mkdir -p src/.stylecop
mv 'src\.stylecop\GlobalStylecopSuppressions.cs' src/.stylecop/GlobalStylecopSuppressions.cs
mv 'src\Directory.Build.proj' src/Directory.Build.proj
rmdir 'src\.stylecop'
```

When you do not have PowerShell 7 (`pwsh`), select bash in `mrepo.json`:

```json
"repo": {
  "shell": "bash",
  …
```

## 3. Create a workstead and a project

A workstead is a group of projects that belong together, a folder directly in `src`. See [structure](structure.md).

```bash
mrepo new workstead Shop
```

| Question | Answer | Why |
| -- | -- | -- |
| Do you want to setup new `Directory.Packages.props` | `n` | The one in the root is enough |
| Do you want to prepare new version file | `y` | Only an item with a `version.json` can be released on its own |
| What is the initial version | `0.1.0` | With three parts, the packages have the same version as the release |
| Should the version be hierarchical | `y` | It matters only for a version with two parts, such as `0.1`: then each project counts only its own commits, see [versioning](versioning.md#synchronized-version-for-all-projects-under-a-workstead) |

The next command works in the workstead, so go there first:

```bash
cd src/Shop
mrepo new project Api
```

Pick **`xunit`** as the test framework and answer `n` to the custom versioning. The project belongs to the workstead and is released with it.

> `tunit` is the first choice in the list, but its tests need [one more setting](good-habits.md#unit-testing) with the .NET 10 SDK.

Now there are two .NET projects, the code in `Api/src` and the tests in `Api/test`. Add a class to the first one, `Api/src/Greeter.cs`:

```csharp
namespace Shop.Api;

public static class Greeter
{
    public static string Greet(string name)
    {
        return $"Hello {name}!";
    }
}
```

## 4. Build it

```bash
mrepo build
```

The command builds the folder you are in: here the whole workstead, in `Api` only the project. `mrepo build -t` runs the tests and `mrepo build -p` creates the packages. The whole repository is built from the root with `dotnet build src`.

> The published version `1.2.0` creates the test project for .NET 6. Change `net6.0` to `net8.0` in `Api/test/Api.Tests.csproj`, otherwise the tests need the .NET 6 runtime.

Look around with `mrepo list --tree` and `mrepo info`. They show the version `0.1.0-alpha` until the new `version.json` is committed in the next step. Then it is `0.1.0`.

## 5. Commit it

```bash
git add .
git commit -m "feat: greet people by their name"
```

The type `feat` is important. The version and the release notes are made from the [commit messages](commit-messages.md).

## 6. Release it

Stay in `src/Shop`, because the folder decides what is released.

```bash
mrepo release
```

1. The tool says that this is the first release and asks for the version. Type `0.1.0`.
2. Look at the preview. The tag will be `Shop/v.0.1.0`, and the change list has one feature.
3. Pick `show release notes`, if you want to see them first, then `release it!`.
4. Confirm that the tool should prepare the commit and the branch.

You are now on the branch `release/Shop/v.0.1.0`. It has one new commit, `release: release of Shop/v.0.1.0`, with the release notes in `docs/Shop/release-notes/0.1.0.md`.

In a real repository you push the branch and merge it with a pull request. Here a local merge is enough:

```bash
git switch main
git merge --ff-only release/Shop/v.0.1.0
```

The last step is the tag. **Do not skip it**, the next release needs to know where this one ended:

```bash
mrepo release tag
```

```text
! The tag Shop/v.0.1.0 has been created at commit 2884b16.
  Now, you can execute: git push origin Shop/v.0.1.0
```

The package of the released version is made with `mrepo build -p`. It is in the folder `.artifacts` in the root, as `Shop.Api.0.1.0.nupkg`.

## 7. Release a change

Change the text in `Greeter.cs`, commit it as a fix and release again:

```bash
git commit -am "fix: say welcome instead of hello"
mrepo release
```

This time the tool does not ask for the version. It found the tag `Shop/v.0.1.0` and one fix after it, so it offers `0.1.1`. Finish it as before: `release it!`, merge, `mrepo release tag`.

> The published version `1.2.0` offers `0.1 (0.1.1)` here. Pick `change version` and type `0.1.1` before `release it!`. Otherwise the package is built as `0.1.0` again.

## Where to go next

- [Release process](releasing.md): pull requests, merge methods, names, and what to do when something goes wrong
- [Commit messages](commit-messages.md): how to write them so that the release notes are useful
- [Commands](mrepo-cli.md) and [configuration](mrepo-json.md): everything the tool can do
- [Triggers](triggers.md): builds and deployments in CI/CD, only for what has changed

## Add mrepo to an existing repository

The tool starts to work with two things: a git repository, and the file `mrepo.json` in its root.

```json
{
  "repo": {
    "name": "my-repository",
    "features": [ "git-version", "packages" ]
  },
  "release": {
    "branches": [ "^refs/heads/main$" ],
    "changes": {
      "minor": [ "feat" ],
      "patch": [ "fix", "perf", "refactor" ],
      "harmless": [ "style", "test", "build", "ci", "docs", "chore" ]
    }
  },
  "types": {
    "dotnet-project": {
      "scripts": {
        "build": "dotnet build src",
        "test": "dotnet test test",
        "pack": "dotnet pack src"
      }
    }
  }
}
```

- Leave out the [features](mrepo-json.md#features) that the repository does not have.
- The projects have to be in `src`, each in a folder of its workstead, see [structure](structure.md).
- The scripts in `types` are for `mrepo build` in a project. To build a whole workstead, add the feature `build-traversal` and a `Directory.Build.proj`, see [building](building.md#traversal-files).

To release from this repository, it needs three more things:

1. **`version.json` in the root.** Write it by hand, the tool cannot create this one: `{ "version": "1.0.0", "publicReleaseRefSpec": [ "^refs/heads/main$" ] }`. Without `publicReleaseRefSpec` all packages get a suffix with the commit, such as `1.4.3-g662ab5c9e8`. See [versioning](versioning.md#global-version-settings-for-entire-mono-repository).
2. **`version.json` in each workstead that is released on its own.** Run `mrepo new version` in its folder and type the version, such as `1.4.2`.
3. **A tag for what is already published**, so that the tool counts from it: `git tag Shop/v.1.4.2 <commit>`.

Commit the files, and `mrepo release` in `src/Shop` offers `1.4.3` for the next fix. The packages get the same version when the projects use `42.Monorepo.GitVersioning`, see [install manually](versioning.md#install-manually).
