# Release process

A release gives a version to a part of the mono-repository and writes down what has changed since the previous one. `mrepo` reads the git history, offers the next version, writes the release notes and prepares the commit. You decide, merge and push.

## The whole flow

```bash
git switch main
git pull --tags                       # the tool needs all tags of the earlier releases

cd src/Shop                           # the folder decides what is released
mrepo release                         # 1. check the version and the notes, then pick "release it!"

git push -u origin release/Shop/v.1.1.0
                                      # 2. create a pull request and merge it to main

git switch main
git pull
mrepo release tag                     # 3. tag the release commit
git push origin Shop/v.1.1.0          # 4. push the tag
```

`mrepo` never pushes anything, and it does not build or publish packages. [Triggers](triggers.md#releases) can do that for you when the release commit gets to `main`.

## The release commit and the tag

A release has two marks in the git history, and **it needs both**.

| | Release commit | Tag |
| -- | -- | -- |
| Example | `release: release of Shop/v.1.1.0` | `Shop/v.1.1.0` |
| Created by | `mrepo release` | `mrepo release tag`, after the merge |
| Contains | the new `version.json` and the release notes | nothing, it only points to the release commit |
| Used by | `mrepo release tag`, to know what to tag, and [triggers](triggers.md#releases), to start a build or a deployment | `mrepo release`, to know where the previous release ended |
| When it is missing | there is nothing to tag, and no release event starts | **the next release does not know about this one** |

`mrepo` finds earlier releases only by their tags. When you forget one, the next `mrepo release` offers the same version again, with all changes that have already been released. For a first release it even says `There is no release yet`. Nothing is lost: [create the tag later](#a-release-has-no-tag) and run the command again.

## Before the first release

- **The folder has a `version.json`.** An item is released on its own only when it has one, see [what is released](#what-is-released). `mrepo new version` creates it.
- **`mrepo.json` has a `release` section.** It says from which branches you release and which commits change which part of the version, see [mrepo.json](mrepo-json.md#release). A repository created by `mrepo new repository` has it.
- **The commits follow the [conventional commits](commit-messages.md).** The version and the notes are made only from them.
- **The clone is complete.** The tool crashes in a shallow clone, and it needs the tags. Repair it with `git fetch --unshallow --tags`.
- **Git knows your name and e-mail**, because the tool creates a commit.
- **No changes are staged.** Other changes in the working tree stay where they are.

The command asks questions, so it needs a terminal. It cannot run in a CI/CD pipeline.

## What is released

The current folder decides:

| You are in | Released item | Tag | Branch | Release notes |
| -- | -- | -- | -- | -- |
| the root, or a folder outside of `src` | the whole repository | `v.1.1.0` | `release/v.1.1.0` | `docs/release-notes/1.1.0.md` |
| `src/Shop` | the workstead `Shop` | `Shop/v.1.1.0` | `release/Shop/v.1.1.0` | `docs/Shop/release-notes/1.1.0.md` |
| `src/Shop/Api` | the project `Shop/Api` | `Shop/Api/v.1.1.0` | `release/Shop/Api/v.1.1.0` | `docs/Shop/Api/release-notes/1.1.0.md` |

- **Only an item with its own `version.json` can be released.** For any other item the tool offers the nearest one above it: `It can be released as part of src/Shop`.
- **The items below are released with it**, except the ones with a `version.json` of their own. The preview lists them under `Released projects`.
- **The changes are all commits in the folder of the item**, for the root all commits in `src`. That includes the changes of the items below which have their own version. They are not released with the item, but they are in its notes and they count for its version.
- One run releases one item. For more items, finish the first release with its tag, then start the second one.

## 1. Prepare the release

```bash
mrepo release
```

The tool shows what it wants to do. Nothing is changed yet.

```text
# Release for workstead Shop
  In branch main
  The current version is 1.0.0-g24f71965a6
  There is just one release with version 1.0.0
# Release preview
  Version: 1.1.0 (1.1.0)
  Tag:     Shop/v.1.1.0
  Notes:   docs/Shop/release-notes/1.1.0.md
! Version.json file needs to be updated as part of the release.
# Released projects
  Shop/v.1.1.0
  ├ Shop/Api/v.1.1.0
  └ Shop/Web/v.1.1.0
# Change list
  1.1.0
  ├ major (breaking changes) [0]
  ├ minor (new features) [1]
  │ └ feat [1]
  ├ patch (code changes) [1]
  │ └ fix [1]
  └ harmless (other changes) [1]
    └ docs [1]
? Please pick what to do next:
> show release notes
  change version
  release it!
  abort
```

| Choice | What it does |
| -- | -- |
| `show unknown changes` | Lists the newest [unknown changes](commit-messages.md#unknown-changes). The choice is there only when such commits exist |
| `show release notes` | Prints the notes as they will be written |
| `change version` | Asks for another version, such as `2.0.0` or `1.1.0-beta.1` |
| `release it!` | Goes on to the last question |
| `abort` | Ends with nothing changed |

After `release it!` comes one more question: `Should I automatically prepare a commit and a new branch`. With **yes** the tool

1. writes the version into `version.json`, when the text in the file differs,
2. writes the release notes,
3. creates the branch, such as `release/Shop/v.1.1.0`, and switches to it,
4. commits these files as `release: release of Shop/v.1.1.0`.

With **no** it only writes the files, see [a release without the automatic commit](#a-release-without-the-automatic-commit).

You can still edit the notes before the merge. Amend the commit, so that there is still only one:

```bash
git commit --amend --no-edit docs/Shop/release-notes/1.1.0.md
```

### The first release

Without an earlier release there is nothing to count from, so the tool asks `What should be the first version` and offers `0.1-alpha`, whatever `version.json` holds. Type the version you want, such as `1.0.0`. The notes contain every change since the start of the history.

### How the version is calculated

The tool takes the version of the last tag and the most important change since then:

| The most important change | Next version after `1.0.3` | Default commits |
| -- | -- | -- |
| major | `2.0.0` | a breaking change: `feat!: …` or the footer `BREAKING CHANGE: …` |
| minor | `1.1.0` | `feat` |
| patch | `1.0.4` | `fix`, `perf`, `refactor` |
| harmless | the tool asks if you want to release anyway | `docs`, `test`, `build`, … |

- The types are configured in [mrepo.json](mrepo-json.md#release). The commits themselves are described in [commit messages](commit-messages.md).
- **[Unknown changes](commit-messages.md#unknown-changes) do not count.** These are the commits without a type, and the ones with a type that `mrepo.json` does not list. Look at them with `show unknown changes`, and use `change version` when one of them is important.
- There is no special rule for `0.x` versions: a breaking change after `0.9.0` offers `1.0.0`. Use `change version` if you do not want that.
- The tool counts from the last tag, not from `version.json`. When you have already set a higher version in the file, for example `2.0.0-beta.1` for the next milestone, pick `change version` and type it.
- How two and three parts of a version behave is described in [versioning](versioning.md#version-with-two-or-three-parts).

### The version of the packages

With **three parts** in `version.json`, such as `1.1.0`, the built packages have the same version as the tag. With **two parts**, such as `1.1`, the patch number comes from the number of commits and it is not the one in the tag: a package built from the release commit `Shop/v.1.1.0` can be `1.1.1`. Use three parts for everything you publish and want to find by its tag.

Build the packages from a branch or a tag that matches `publicReleaseRefSpec` in `version.json`, otherwise the version gets a suffix with the commit, such as `1.1.0-gc6227ac43f`.

## 2. Merge the release commit

Push the branch, create a pull request and merge it to `main`. **The message of the release commit must stay as it is**, because the tag is created from it.

| Merge method in GitHub | Works | What to know |
| -- | -- | -- |
| Rebase and merge | yes, recommended | Keeps the message and the history is a simple line |
| Create a merge commit | yes | The release commit is not the last one on `main`, so `mrepo release tag` asks which commit to tag. Answer `y`. The merge commit is an unknown change in the next release |
| Squash and merge | only with a corrected title | GitHub adds the number of the pull request to the title: `release: release of Shop/v.1.1.0 (#12)`. Remove ` (#12)` before you confirm, otherwise `mrepo release tag` crashes |

**Merge the release before other changes of the same item.** With a rebase or a squash, a change that gets to `main` between the preparation and the merge is inside the release, but it is not in the notes of this release and not in the next one either. When it happens, close the pull request, delete the branch and [prepare the release again](#the-release-branch-already-exists).

## 3. Tag the release

After the merge:

```bash
git switch main
git pull
mrepo release tag
```

```text
! The tag Shop/v.1.1.0 has been created at commit c6227ac.
  Now, you can execute: git push origin Shop/v.1.1.0
```

The command takes the newest release commit from the last 200 commits of the branch. The current folder does not matter. When the release commit is not the last commit of the branch, it asks:

```text
  The release commit is not on the HEAD.
? Do you want to tag the release commit c5b589a (y) or the current HEAD (n): (y/n)
```

Answer **`y`**. The answer `n` puts the tag on the last commit, so all changes between the two would be missing in the next release.

## 4. Push the tag

```bash
git push origin Shop/v.1.1.0
```

Without this step the release is known only in your clone, and your colleagues are offered the same version again.

## Release notes

The notes are a markdown file in the `docs` folder of the item, one file per version:

```markdown
# Release v.1.1.0

- Tagged as `Shop/v.1.1.0`
- At 12/28/2026 1:54:03 AM

## New features

- list the open orders
  - [https://example.com/issues/12](https://example.com/issues/12)

## Minor changes

- fix: show the price with the tax
```

- The sections are `Breaking changes`, `New features`, `Minor changes` and `Unknown changes`. A section without a change is left out, and so are the harmless changes.
- The text is the description of the commit, so [write it for the reader of the notes](commit-messages.md).
- Ids of issues in the message become links when `issueUrlTemplate` is set in [mrepo.json](mrepo-json.md#release), see [links to issues](commit-messages.md#links-to-issues).
- A breaking change is listed twice: under `Breaking changes`, and in the section of its type.

## A release without the automatic commit

Answer `n` to the question about the commit when you want to add something to the release, or when your branches are named differently. The tool writes `version.json` and the notes and leaves them uncommitted. The rest is yours, and **the message of the commit has to be exactly in this form**:

```bash
git switch -c release/Shop/v.1.1.0
git add src/Shop/version.json docs/Shop/release-notes/1.1.0.md
git commit -m "release: release of Shop/v.1.1.0"
```

Continue with the [merge](#2-merge-the-release-commit).

## When something goes wrong

### A release has no tag

`mrepo release` offers a version that is already released, or it says `There is no release yet`. First get the tags that others have created:

```bash
git fetch --tags
```

When the tag does not exist at all, find the release commit and tag it. The name of the tag is in the message:

```bash
git log --oneline --grep "^release:"
git tag Shop/v.1.1.0 2ffd052
git push origin Shop/v.1.1.0
```

Do it this way also when two releases wait for their tags, because `mrepo release tag` sees only the newest one.

### The release branch already exists

The tool ends with `NameConflictException`. The files are already written, but there is no commit. It happens when you prepare the same release for the second time. Remove the old attempt and start again:

```bash
git restore src/Shop/version.json
git clean -f docs/Shop/release-notes/1.1.0.md
git branch -D release/Shop/v.1.1.0
mrepo release
```

### All messages

| Message | Reason | What to do |
| -- | -- | -- |
| `The current branch is not releasable` | The branch does not match `release.branches` in `mrepo.json` | Switch to `main`. `mrepo release` lets you continue anyway, `mrepo release tag` does not |
| `Project … is not releasable by its own` | The item has no `version.json` | Continue with the offered item above it, or add the file with `mrepo new version` |
| `No changes has been detected, the release is aborted` | No commit has changed the folder of the item since the last release. For the root only `src` counts | Check the folder you are in |
| `There are no changes which should affect the version.` or `There are only unknown changes` | All changes are harmless or unknown | Answer `y` to release anyway, then type the version |
| `There are already files in the staging area, please do the changes manually.` | Something was staged, so the tool has written the files without a commit | Commit them [by hand](#a-release-without-the-automatic-commit), or undo them, unstage your changes and start again |
| `There is nothing to tag` | The newest release commit has its tag | Nothing. For an older release see [a release has no tag](#a-release-has-no-tag) |
| `InvalidSpecificationException` or `ArgumentOutOfRangeException` from `mrepo release tag` | The message of the release commit was changed, for example to `release: release of v.1.1.0 (#12)` | Tag the commit [by hand](#a-release-has-no-tag), with the right name |

A staged file that is new for git is not noticed: it becomes a part of the release commit. Check `git status` before you start.

### Take a release back

Before the merge, close the pull request and delete the branch. After the merge, revert the release commit, and delete the tag if it exists:

```bash
git revert <release commit>
git tag -d Shop/v.1.1.0
git push origin --delete Shop/v.1.1.0
```

`mrepo release tag` does not know about the revert. Do not run it until there is a newer release commit.

## Limits

- **Old branches.** When a branch that started more than 100 commits before the last release is merged, the next release can list changes that have already been released, and offer a wrong version. Rebase old branches before the merge, and check the notes in the preview.
- **Only tags.** Earlier releases are not read from the release commits, so a tag is always needed.
- **No CI/CD.** `mrepo release` always asks. A release from a pipeline is planned, see the [road map](../42for.net/monorepo/road-map.md).
