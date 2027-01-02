# Release process

A release gives a version to a part of the mono-repository and writes down what has changed since the previous one. `mrepo` reads the git history, offers the next version, writes the release notes and prepares the commit. You decide, merge and push.

The part is called an **item**: the whole repository, a workstead (a folder directly in `src`, such as `src/Shop`) or a project in it (`src/Shop/Api`). See [structure](structure.md#how-the-tool-sees-the-folders).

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

`mrepo release` runs in the folder of the item. All `git` commands with a path in this guide run in the root of the repository.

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

- **The folder has a `version.json`.** An item is released on its own only when it has one, see [what is released](#what-is-released). `mrepo new version` creates it, but only below another one. The first one, in the root, comes from `mrepo new repository`, or you [write it by hand](versioning.md#global-version-settings-for-entire-mono-repository).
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
- **The changes are all commits in the folder of the item**, for the root all commits in `src`. A change in an item below counts too, also when that item has its own `version.json`. The change is then in the notes and in the version of the upper item, but the lower item itself is not released.
- One run releases one item. To release several items, finish the first release with its tag, then start the next one.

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

1. writes the version into `version.json`, when the text in the file differs; comments in the file get lost,
2. writes the release notes,
3. creates the branch, such as `release/Shop/v.1.1.0`, and switches to it,
4. commits these files as `release: release of Shop/v.1.1.0`.

With **no** it only writes the files, see [a release without the automatic commit](#a-release-without-the-automatic-commit).

You can still edit the notes before the merge. Amend the commit, so that there is still only one. In the root of the repository:

```bash
git commit --amend --no-edit docs/Shop/release-notes/1.1.0.md
```

When the branch is already pushed, push it again with `git push --force-with-lease`. Git suggests `git pull` instead, but that would add a second release commit.

### The first release

Without an earlier release there is nothing to count from, so the tool asks `What should be the first version` and offers `0.1-alpha`, whatever `version.json` holds. Type the version you want, such as `1.0.0`. The notes contain every change since the start of the history.

### How the version is calculated

The tool takes the tag with the highest version and the most important change since then. A stable release counts from any branch, a prerelease [only from this one](#a-prerelease-of-another-branch).

| The most important change | Next version after `1.0.3` | Default commits |
| -- | -- | -- |
| major | `2.0.0` | a breaking change: `feat!: …` or the footer `BREAKING CHANGE: …` |
| minor | `1.1.0` | `feat` |
| patch | `1.0.4` | `fix`, `perf`, `refactor` |
| harmless | the tool asks if you want to release anyway | `docs`, `test`, `build`, … |

- The types are configured in [mrepo.json](mrepo-json.md#release). The commits themselves are described in [commit messages](commit-messages.md).
- **[Unknown changes](commit-messages.md#unknown-changes) do not count.** These are the commits without a type, and the ones with a type that `mrepo.json` does not list. Look at them with `show unknown changes`, and use `change version` when one of them is important.
- There is no special rule for `0.x` versions after a stable release: a breaking change after `0.9.0` offers `1.0.0`. Use `change version` if you do not want that.
- When the last release of the branch is a prerelease, such as `2.0.0-beta.1`, the tool offers its [final version](#prerelease-versions).
- The tool counts from the tag, not from `version.json`. When you have already set a higher version in the file, for example `2.0.0-beta.1` for the next milestone, pick `change version` and type it.
- How two and three parts of a version behave is described in [versioning](versioning.md#version-with-two-or-three-parts).

### Prerelease versions

To release a beta, pick `change version` and type it, such as `2.0.0-beta.1`. The next `mrepo release` offers its final version:

```text
! The last release 2.0.0-beta.1 is a prerelease, so its final version 2.0.0 is offered. It has all changes since 1.0.3.
  Pick 'change version' to release another prerelease.
```

- **The final version.** Pick `release it!`. A new commit is not needed, so you can release the last beta as it is.
- **Another beta.** Pick `change version` and type it, such as `2.0.0-beta.2`. The tool does not offer the next number of a beta.

The final version has to be high enough for the most important change since the last stable release. Otherwise the tool offers a higher one:

| Last stable release | Last prerelease | The most important change since the stable release | Offered version |
| -- | -- | -- | -- |
| `1.0.3` | `2.0.0-beta.1` | any | `2.0.0` |
| `1.0.3` | `1.1.0-beta.1` | minor, patch or harmless | `1.1.0` |
| `1.0.3` | `1.1.0-beta.1` | major | `2.0.0` |
| `1.0.3` | `1.0.4-beta.1` | minor | `1.1.0` |
| `0.9.0` | `0.10.0-beta.1` | any | `0.10.0` |
| `0.9.0` | `0.9.1-beta.1` | major | `1.0.0` |
| none | `1.0.0-beta.1` | any | `1.0.0` |

In `0.x` a final version with a new minor number is high enough for a breaking change, so `0.10.0` is offered. `0.9.1` is too low, and then the tool offers `1.0.0`, as after a stable release.

The notes and the change list depend on the version in the preview. A stable version has all changes since the last stable release, so the notes of `2.0.0` contain the changes of all its betas. A prerelease has only the changes since the last release. When there are none, the tool says `There are no changes since 2.0.0-beta.1`, but it lets you release the empty beta.

#### A prerelease of another branch

A prerelease counts only when its tag is in the history of the current branch. After `2.0.0-beta.1` in the branch `next`, a fix on `main` is offered as `1.0.4`, because `main` does not have the changes of the beta:

```text
! The prerelease 2.0.0-beta.1 is not in the history of this branch, so it does not count.
```

After the merge of `next` to `main` the beta counts there too, and the tool offers `2.0.0`. This works only when the merge keeps the commit with the tag, as a merge commit does. A squash or a rebase creates new commits without the tag. The beta then does not count, and the tool takes the last release that `main` has, with all changes since then. The offered version can be lower than the one in `version.json`. Check it, and use `change version` when it is not the one you want.

### The version of the packages

With **three parts** in `version.json`, such as `1.1.0`, the built packages have the same version as the tag. With **two parts**, such as `1.1`, the patch number comes from the number of commits and it is not the one in the tag: a package built from the release commit `Shop/v.1.1.0` can be `1.1.1`. Use three parts for everything you publish and want to find by its tag.

Build the packages from a branch that matches `publicReleaseRefSpec` in `version.json`, otherwise the version gets a suffix with the commit, such as `1.1.0-gc6227ac43f`. A tag that matches works only in a CI/CD build that was started by the tag. When you check out a tag on your computer, the suffix is always there.

## 2. Merge the release commit

Push the branch, create a pull request and merge it to `main`. **The message of the release commit must stay as it is**, because the tag is created from it.

| Merge method in GitHub | Works | What to know |
| -- | -- | -- |
| Rebase and merge | yes, recommended | Keeps the message and the history is a simple line |
| Create a merge commit | yes | The release commit is not the last one on `main`, so `mrepo release tag` asks which commit to tag. Answer `y`. The merge commit is an unknown change in the next release |
| Squash and merge | only with a corrected title | GitHub adds the number of the pull request to the title: `release: release of Shop/v.1.1.0 (#12)`. Remove ` (#12)` before you confirm, otherwise `mrepo release tag` crashes |

**Merge the release before other changes of the same item.** With a rebase or a squash, a change that gets to `main` between the preparation and the merge is inside the release, but it is not in the notes of this release and not in the next one either. Only the final version after a prerelease has it in its notes. When it happens, close the pull request, delete the branch and [prepare the release again](#the-release-branch-already-exists).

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

**Run it right after the merge, and check the version in the message.** The command looks for the release commit in the last 200 commits. When another pull request was merged with a merge commit in the meantime, it can find an older release and say `There is nothing to tag`. Then [create the tag by hand](#a-release-has-no-tag).

The current folder does not matter. When the release commit is not the last commit of the branch, it asks:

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

Answer `n` to the question about the commit when you want to add something to the release, or when your branches are named differently. The tool writes `version.json` and the notes and leaves them uncommitted. The rest is yours, and **the message of the commit has to be exactly in this form**. In the root of the repository:

```bash
git switch -c release/Shop/v.1.1.0
git add src/Shop/version.json docs/Shop/release-notes/1.1.0.md
git commit -m "release: release of Shop/v.1.1.0"
```

Continue with the [merge](#2-merge-the-release-commit).

## When something goes wrong

### A release has no tag

`mrepo release` offers a version that is already released, or it says `There is no release yet`. First get the commits and the tags of the others. The tag alone is not enough for a prerelease, because it counts only with its commit:

```bash
git pull --tags
```

When the tag does not exist at all, find the release commit and tag it. Look for its release notes, because a squash can replace its message:

```bash
git log --oneline -- :/docs/Shop/release-notes/1.1.0.md
git tag Shop/v.1.1.0 2ffd052
git push origin Shop/v.1.1.0
```

The first command lists the commits that changed the notes, the newest first. Tag the one with the release, not a later correction of the notes. `:/` is the root of the repository, so the command works in any folder.

Do it this way also when two releases wait for their tags, because `mrepo release tag` sees only one of them.

### The release branch already exists

It happens when you prepare the same release for the second time. The tool stops before it writes anything:

```text
! The branch release/Shop/v.1.1.0 already exists.
  Nothing has been changed. Delete the branch release/Shop/v.1.1.0, or start the release again and pick 'change version'.
```

Before you delete the old branch, look if its release notes are already on `main`:

```bash
git switch main
git pull --tags                                 # get the changes of the others
git log --oneline -- :/docs/Shop/release-notes/1.1.0.md
```

The last command lists the commits that changed the notes, the newest first. Do not look for the message `release: …` instead, because a squash can replace it.

- **The old release is there, and nobody has [taken it back](#take-a-release-back).** Only its tag is missing. [Create the tag](#a-release-has-no-tag) and do not release again.
- **Nothing is listed, or the release was taken back.** Save what you need from the old branch: edited notes, and commits that are nowhere else. Then delete it and start again:

  ```bash
  git branch -D release/Shop/v.1.1.0
  git push origin --delete release/Shop/v.1.1.0   # only when the old branch was pushed
  mrepo release
  ```

The tool looks only at the branches of your clone. When the old branch is only on the server, for example from a colleague, the tool prepares the release, and usually the push is rejected. Look at `main` in the same way then. When the old release is there, do not push the new one. When it is still an open pull request, ask its author. Otherwise delete the branch on the server and push again.

#### Another branch is in the way

Git cannot have a branch `release` together with `release/Shop/v.1.1.0`, because it keeps the second one in a folder `release`. The tool then names the branch that is in the way:

```text
! The branch release/Shop/v.1.1.0 cannot be created because of the existing branch release.
  Nothing has been changed. Rename or delete the branch release, another version does not help.
```

| Branch in the way | What to do |
| -- | -- |
| `release` or `release/Shop` | It stops every release of the item. Rename it, for example with `git branch -m release old-release`, or delete it |
| `release/Shop/v.1.1.0/fix` | Delete or rename it, or release another version |

The server has the same limit. When the branch `release` is there too, the push is rejected until it is renamed or deleted on the server.

On Windows and macOS the letter case does not matter, because `Release` and `release` are the same folder there. A branch `Release` is in the way too, and `Release/Shop/V.1.1.0` counts as [the release branch itself](#the-release-branch-already-exists).

When you have to keep the branch, prepare the release [without the automatic commit](#a-release-without-the-automatic-commit), in a branch with another name, such as `release-Shop-v.1.1.0`.

### All messages

| Message | Reason | What to do |
| -- | -- | -- |
| `There is nothing releasable on current position of the mono-repository.` | There is no `version.json`, neither in the item nor above it | See [before the first release](#before-the-first-release) |
| `Current branch is not marked as releasable` from `mrepo release`, or `The current branch is not releasable` from `mrepo release tag` | The branch does not match `release.branches` in `mrepo.json` | Switch to `main`. `mrepo release` lets you continue anyway, `mrepo release tag` does not |
| `Project … is not releasable by its own` | The item has no `version.json` | Continue with the offered item above it, or add the file with `mrepo new version` |
| `No changes have been detected, the release is aborted` | No commit has changed the folder of the item since the last release. After a prerelease, the tool looks for a change since the last stable release. For the root only `src` counts | Check the folder you are in |
| `The prerelease … is not in the history of this branch, so it does not count.` | The highest version is a prerelease of [another branch](#a-prerelease-of-another-branch), its tag is on a commit from before a squash or a rebase, or your local branch is behind | Run `git pull` first. Then check the offered version, and use `change version` when you want another one |
| `There are no changes since …` | You have typed another prerelease, and nothing has changed since the last one | Release it anyway, or pick `change version` or `abort` |
| `There are no changes which should affect the version.` or `There are only unknown changes` | All changes are harmless or unknown | Answer `y` to release anyway, then type the version |
| `The branch … already exists.` | You have prepared the same release before | See [the release branch already exists](#the-release-branch-already-exists) |
| `The branch … cannot be created because of the existing branch ….` | Git cannot have both branches, for example `release` and `release/v.1.1.0` | Rename or delete [the branch in the way](#another-branch-is-in-the-way) |
| `There are already files in the staging area, please do the changes manually.` | Something was staged, so the tool has written the files without a commit | Commit them [by hand](#a-release-without-the-automatic-commit), or undo them, unstage your changes and start again |
| `No release commit has been found.` | The last 200 commits have no message that starts with `release:`. The release is not merged yet, or the title of the pull request replaced the message | Merge it and run `git pull`, or tag the commit [by hand](#a-release-has-no-tag) |
| `There is nothing to tag, the last release is already tagged as '…'` | The release commit that the tool has found has its tag. With merge commits it can be an older one | Nothing, when it is the release you mean. Otherwise tag the commit [by hand](#a-release-has-no-tag) |
| `InvalidSpecificationException` or `ArgumentOutOfRangeException` from `mrepo release tag` | The message of the release commit was changed, for example to `release: release of v.1.1.0 (#12)` | Tag the commit [by hand](#a-release-has-no-tag), with the right name |

The tool notices only staged changes of existing files. A staged new or deleted file becomes a part of the release commit without a message. Check `git status` before you start.

### Take a release back

Before the merge, close the pull request and delete the branch. After the merge, revert the release commit, and delete the tag if it exists:

```bash
git revert <release commit>
git branch -D release/Shop/v.1.1.0              # when it is still there, the next release stops
git push origin --delete release/Shop/v.1.1.0   # when it is still there, the next push is rejected
git tag -d Shop/v.1.1.0
git push origin --delete Shop/v.1.1.0
```

- Everybody who already has the tag has to delete it too, with `git tag -d Shop/v.1.1.0`. Otherwise the tool still counts from it in their clone.
- The next release offers the same version again, with all changes. The revert is in its notes as an unknown change, so remove that line by hand.

`mrepo release tag` does not know about the revert. Do not run it until there is a newer release commit.

## Limits

- **Fixes of old versions.** In a branch such as `support/1.x` the tool counts from the highest stable version of all branches too. After `2.0.0` on `main` it offers `2.0.1` there. Pick `change version` and type `1.0.1`. A prerelease on `main` does not count there.
- **Only tags.** Earlier releases are not read from the release commits, so a tag is always needed.
- **No CI/CD.** `mrepo release` always asks. A release from a pipeline is planned, see the [road map](../42for.net/monorepo/road-map.md).
