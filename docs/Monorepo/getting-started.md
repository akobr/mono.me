# Getting started

From an empty folder to the first release. The example creates a mono-repository with the workstead `Shop`, which has one project, `Api`, and releases it as version `0.1.0`.

## 1. Install the tool

You need [git](https://git-scm.com/) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet tool install 42.Monorepo.Cli --global --prerelease
mrepo --version
```

> The newest published version is `1.2.0-g946c3335e0`. It needs the .NET 8 runtime as well. This documentation describes the code in the `main` branch, which is newer; the differences are [listed with the commands](mrepo-cli.md#the-published-version).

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
| Coding standards | StyleCop and Sonar analyzers for every project, see [coding standards](coding-standards.md) |

Two generated files need a small correction before you go on.

**`mrepo.json`**: add `chore` to the harmless types. Otherwise the commits `chore: …` are unknown changes in your releases.

```json
"harmless": [ "chore", "style", "test", "build", "ci", "docs" ]
```

**`Directory.Packages.props`**: add the version of `FluentAssertions`, because every new test project uses it. The version `7.2.2` is the last one with a free license for all uses. The command needs a git repository, so create it first:

```bash
git init -b main
mrepo new package FluentAssertions 7.2.2
git add .
git commit -m "chore: init the mono-repo"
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
| Should the version be hierarchical | `y` | Each project counts only its own commits, see [versioning](versioning.md#synchronized-version-for-all-projects-under-a-workstead) |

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

Look around with `mrepo list --tree` and `mrepo info`.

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

## Where to go next

- [Release process](releasing.md): pull requests, merge methods, names, and what to do when something goes wrong
- [Commit messages](commit-messages.md): how to write them so that the release notes are useful
- [Commands](mrepo-cli.md) and [configuration](mrepo-json.md): everything the tool can do
- [Triggers](triggers.md): builds and deployments in CI/CD, only for what has changed

## Add mrepo to an existing repository

The tool needs only two things: a git repository, and the file `mrepo.json` in its root. Every other part is optional.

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
  }
}
```

- Leave out the [features](mrepo-json.md#features) that the repository does not have.
- The projects have to be in `src`, each in a folder of its workstead, see [structure](structure.md).
- When a version is already published, mark it with a tag before the first release, so that the tool counts from it: `git tag Shop/v.1.4.2 <commit>`.
