# Release process

A release gives a version to a part of the mono-repository and writes down what has changed since the previous one. `mrepo` reads the git history, offers the next version, writes the release notes and prepares the commit. You decide, merge and push. A pipeline can do all of it [without questions](#release-from-a-pipeline).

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

With questions, `mrepo` never pushes anything. Only the option [`--yes`](#release-from-a-pipeline) does. It also does not build or publish packages. [Triggers](triggers.md#releases) can do that for you when the release commit gets to `main`.

## The release commit and the tag

A release has two marks in the git history, and **it needs both**.

| | Release commit | Tag |
| -- | -- | -- |
| Example | `release: release of Shop/v.1.1.0` | `Shop/v.1.1.0` |
| Created by | `mrepo release` | `mrepo release tag`, after the merge, or `mrepo release --yes` together with the commit |
| Contains | the new `version.json` and the release notes | nothing, it only points to the release commit |
| Used by | `mrepo release tag`, to know what to tag, and [triggers](triggers.md#releases), to start a build or a deployment | `mrepo release`, to know where the previous release ended |
| When it is missing | there is nothing to tag, and no release event starts | **the next release does not know about this one** |

`mrepo` finds earlier releases only by their tags. When you forget one, the next `mrepo release` offers the same version again, with all changes that have already been released. For a first release it even says `There is no release yet`. Nothing is lost: [create the tag later](#a-release-has-no-tag) and run the command again.

## Before the first release

- **The folder has a `version.json`.** An item is released on its own only when it has one, see [what is released](#what-is-released). `mrepo new version` creates it, but only below another one. The first one, in the root, comes from `mrepo new repository`, or you [write it by hand](versioning.md#global-version-settings-for-entire-mono-repository).
- **`mrepo.json` has a `release` section.** It says from which branches you release and which commits change which part of the version, see [mrepo.json](mrepo-json.md#release). A repository created by `mrepo new repository` has it.
- **The commits follow the [conventional commits](commit-messages.md).** The version and the notes are made only from them.
- **The clone is complete.** With questions the tool crashes in a shallow clone, and it needs the tags. Repair it with `git fetch --unshallow --tags`.
- **Git knows your name and e-mail**, because the tool creates a commit.
- **No changes are staged.** Other changes in the working tree stay where they are.

The command asks questions, so it needs a terminal. Without one it changes nothing and ends with exit code 2. A pipeline uses the [options for a release without questions](#release-from-a-pipeline).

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

When you know the version already, say it: `mrepo release --version 2.0.0`. The tool then does not ask for a version, and it does not stop when nothing has changed. The menu still comes.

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
| Squash and merge | yes | GitHub adds the number of the pull request to the title: `release: release of Shop/v.1.1.0 (#12)`. The tool knows it. Do not change the rest |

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

The command takes the release commit that got to the branch as the last one: a commit with a message in the form `release: release of Shop/v.1.1.0`. A release that was [reverted](#take-a-release-back) later does not count. When two releases wait for their tags, it sees only the one that was merged last, see [a release has no tag](#a-release-has-no-tag).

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

`mrepo release tag --yes` does both steps at once: it creates the tag at the release commit without a question, and pushes it.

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

## Release from a pipeline

```bash
cd src/Shop
mrepo release --yes
```

This is the whole release, without a question: the version, the notes, the commit and the tag. The commit and the tag are pushed to the current branch, both or none of them. See it first with `mrepo release --dry-run`, which does all checks and changes nothing.

```text
Release of workstead Shop
  Branch:        main
  Last release:  1.0.0
  Changes:       0 major, 1 minor, 1 patch, 1 harmless, 0 unknown
  Version:       1.1.0
  Version file:  src/Shop/version.json (1.0.0 -> 1.1.0)
  Notes:         docs/Shop/release-notes/1.1.0.md
  Tag:           Shop/v.1.1.0
  Publish:       push the commit and the tag to main on origin

Pushing to 'origin'...
Released Shop/v.1.1.0 at commit c6227ac.
```

It works on your computer too, and it is the same there.

### The options

| Option | |
| -- | -- |
| `-y`, `--yes` | Ask nothing, and release |
| `-n`, `--dry-run` | Ask nothing. Check everything and show the release with its notes, but change nothing |
| `--version <version>` | Release this version, also when nothing has changed |
| `--publish <how>` | How the release gets to the others, see below |
| `--remote <name>` | The remote, `origin` by default |

| `--publish` | What happens | Your clone afterwards |
| -- | -- | -- |
| `push`, the default | The commit and the tag go directly to the current branch on the remote | Has the commit and the tag |
| `pr` | The branch `release/Shop/v.1.1.0` is pushed, and a pull request is opened on GitHub. Its merge is the release, and [the tag comes after it](#a-pull-request-and-the-tag-after-it) | Is not changed |
| `branch` | The branch `release/Shop/v.1.1.0` is created only in the clone, for example to edit the notes. Nothing is pushed | Has the new branch checked out |

### The version

Without `--version` the tool [calculates it](#how-the-version-is-calculated), as with questions. Nobody can confirm it here, so the tool stops when it is not sure:

| Since the last release | Result |
| -- | -- |
| A breaking change, a feature or a fix | The next version |
| No change, or only harmless ones. Unknown ones can be among them | Nothing to release, exit code `42` |
| Only [unknown changes](commit-messages.md#unknown-changes) | Needs `--version` |

These cases always need `--version` too:

- the first release,
- a change after a prerelease, because the next release can be the final one or another beta,
- a last release that is not in the history of the branch, such as `2.0.0` in the branch `support/1.x`,
- a merged release without its tag. Create the [tag](#a-release-has-no-tag) instead. With `--version` a warning names it, and the notes can have its changes again.

### When it stops

A pipeline cannot notice that something looks wrong, so these checks are stricter than with questions. All of them come before the first change:

- The folder is a workstead or a project **with its own `version.json`**. The whole repository can be released only with questions.
- The branch is one of `release.branches`, and it is checked out, not only its commit.
- The clone has the whole history, every release tag of the item that the remote has, at the same commit, and **the same last commit**. A release tag that is only in the clone counts too, so push it or delete it first.
- The remote is one repository. With a second push URL the release could end in only one of them. When the remote is fetched from one repository and pushed to another one, such as a fork, the second one counts. `git fetch origin` does not read that one, so get its commits and tags by its URL.
- Nothing is staged, and `version.json` has no change without a commit. Other changes do not matter, and they do not get into the release.
- The version is higher than the last one. Its tag, its notes and its branch do not exist yet.
- The folder of the notes, such as `docs/Shop`, is no link and no submodule, and neither is `version.json`.
- Git knows a name and an e-mail for the commit.
- For `--publish pr`: the [GitHub CLI](https://cli.github.com/) `gh` is installed and signed in.

When somebody else pushes at the same moment, the push is refused and nothing is released. The clone is as before, so get the new commits and run the command again.

The push runs the hook `pre-push` of the clone, when there is one. A hook that asks at the terminal waits for an answer there, so turn it off for a pipeline.

### The sign-in

The tool starts the installed `git`, so **everything that works for `git push` works here**: a credential helper, an SSH key, or the token of `actions/checkout`. When git has no sign-in for an HTTPS remote, or its user name and password are not valid, the tool tries it once more with the sign-in of `gh`: `gh auth login` on your computer, or the variable `GH_TOKEN` in a pipeline. Nothing has to be set up for it, and the token is not saved anywhere.

A sign-in that is valid but may not push is not replaced, and neither is the token that `actions/checkout` has saved. Give `actions/checkout` the right token, or set `persist-credentials: false` there.

The pull request is always opened with the sign-in of `gh`. It finds the repository by the URL of the remote, so the URL has to name the real server, such as `git@github.com:demo/shop.git`, and not an alias from your SSH settings.

Neither git nor `gh` asks for a password. Without a sign-in the command fails. An SSH key needs an agent or no passphrase, and the remote has to be a known host. When git uses another program than OpenSSH, such as `plink`, tell it yourself not to ask: `plink -batch`.

The name and the e-mail of the commit come from `git config`, or from the variables `GIT_AUTHOR_NAME`, `GIT_AUTHOR_EMAIL`, `GIT_COMMITTER_NAME` and `GIT_COMMITTER_EMAIL`.

**The release commit is not signed**, also when `commit.gpgsign` is on. A branch that requires signed commits refuses the push.

### The exit codes

| Code | Meaning |
| -- | -- |
| `0` | Done: released, the pull request is open, or the dry run has found a release |
| `42` | Nothing to release, or nothing to tag |
| `40` | Stopped with Ctrl+C, or by the signal `SIGTERM`. During a push the release can be on the remote or not, so look there |
| anything else | Failed. `2` is a check that did not pass or a refused push, `3` the wrong folder or branch |

The reason of a failure is on the error output. In GitHub Actions it is an annotation of the run. Nothing to release, or nothing to tag, is no failure, and its message is a normal line of the output.

### An example for GitHub Actions

Somebody starts this workflow by hand and says what to release:

```yaml
name: Release

on:
  workflow_dispatch:
    inputs:
      item:
        description: The folder, such as src/Shop
        required: true
      version:
        description: Only when it cannot be calculated

permissions:
  contents: write # the push

jobs:
  release:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
        with:
          ref: main
          fetch-depth: 0 # the whole history and all tags
      - run: dotnet tool install 42.Monorepo.Cli --global --version "<version>"
      - working-directory: ${{ inputs.item }}
        env:
          VERSION: ${{ inputs.version }}
          GIT_AUTHOR_NAME: github-actions[bot]
          GIT_AUTHOR_EMAIL: 41898282+github-actions[bot]@users.noreply.github.com
          GIT_COMMITTER_NAME: github-actions[bot]
          GIT_COMMITTER_EMAIL: 41898282+github-actions[bot]@users.noreply.github.com
        run: |
          code=0
          mrepo release --yes ${VERSION:+--version "$VERSION"} || code=$?

          # Nothing to release is no failure.
          if [ "$code" -ne 0 ] && [ "$code" -ne 42 ]; then exit "$code"; fi
```

- **The published version of the tool does not have these options yet.** Pack and install [the newest code](mrepo-cli.md#install-the-newest-code) in a step of the workflow.
- To release after every merge, start the workflow with `push` to `main` instead, and write the folder into it.
- When you cancel a run, the release can still go through, because GitHub stops only the shell of the step. Look if the tag is there.
- Two runs at the same time do no harm. One of them wins, the other one fails and can run again.
- **A push with the token of GitHub Actions starts no other workflow**, neither for the commit nor for the tag. When a [trigger](triggers.md#releases) has to build the release, give `actions/checkout` the `token` of a GitHub App or of a person.
- When `main` takes only pull requests, the push is refused. Let that app or person bypass the rule, or open a pull request.
- Other systems often check out only a commit. Run `git switch main` first.

### A pull request, and the tag after it

The same workflow opens a pull request with three changes. One more permission:

```yaml
permissions:
  contents: write
  pull-requests: write
```

One more variable in `env` of the last step:

```yaml
          GH_TOKEN: ${{ github.token }}
```

And one more option in its command. The other lines stay as they are:

```yaml
          mrepo release --yes --publish pr ${VERSION:+--version "$VERSION"} || code=$?
```

Start it by hand when you want to release, and **not after every merge**. While the pull request of `1.0.1` is open, a run after a new feature opens another one for `1.1.0`. Merge only the newest one, and close the older one. Git does not always stop you: with two parts in `version.json`, such as `1.0`, the release `1.0.1` does not change the file, so there is no conflict. A run after the merge of the release itself can come before its tag, and then it fails.

GitHub allows it only after you check `Allow GitHub Actions to create and approve pull requests` in the settings of the repository. The workflows of a pull request that was opened with this token wait until somebody presses `Approve workflows to run`. With the token of a GitHub App or of a person they start at once.

The [merge](#2-merge-the-release-commit) is the release. **Merge it before other changes of the same item.** After a squash or a rebase, a change that was merged in the meantime counts as released, and the notes do not have it. A second workflow creates the tag after it:

```yaml
name: Release tag

on:
  push:
    branches: [main]

permissions:
  contents: write

jobs:
  tag:
    runs-on: ubuntu-latest
    steps:
      # Without 'ref: main': each run has to see the commit of its own push, so two releases after each other get both tags.
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      - run: dotnet tool install 42.Monorepo.Cli --global --version "<version>"
      - run: |
          code=0
          mrepo release tag --yes || code=$?

          # No new release is no failure.
          if [ "$code" -ne 0 ] && [ "$code" -ne 42 ]; then exit "$code"; fi
```

`mrepo release tag --yes` tags the release that was merged last. When other releases have no tag yet, such as two of them in one push, a warning names them. `mrepo release tag Shop/v.1.1.0 --yes` tags exactly this release, and fails when it is not merged. The command never moves a tag: when it already points to another commit, the command fails. It fails also for a release that comes after a higher one, such as `1.0.1` after `1.1.0`, because its commit has the changes of both. [Take one of them back](#take-a-release-back). `--dry-run` and `--remote` work here too.

## When something goes wrong

### A release has no tag

`mrepo release` offers a version that is already released, or it says `There is no release yet`. First get the commits and the tags of the others. The tag alone is not enough for a prerelease, because it counts only with its commit:

```bash
git pull --tags
```

When the tag does not exist at all, find the release commit and tag it. The name of the tag is in the message:

```bash
git log --oneline --grep "^release:"
git tag Shop/v.1.1.0 2ffd052
git push origin Shop/v.1.1.0
```

Or let the tool find the commit, create the tag and push it. This works also when two releases wait for their tags:

```bash
mrepo release tag Shop/v.1.1.0 --yes
```

### The release branch already exists

The tool ends with `NameConflictException`. The files are already written, but there is no commit. It happens when you prepare the same release for the second time. Remove the old attempt in the root of the repository, then start again in the folder of the item:

```bash
cd ../..                                        # from src/Shop to the root
git switch main
git restore src/Shop/version.json
git clean -f docs/Shop/release-notes/1.1.0.md
git pull --tags                                 # get the changes of the others
git branch -D release/Shop/v.1.1.0
git push origin --delete release/Shop/v.1.1.0   # only when the old branch was pushed

cd src/Shop
mrepo release
```

### All messages

| Message | Reason | What to do |
| -- | -- | -- |
| `There is nothing releasable on current position of the mono-repository.` | There is no `version.json`, neither in the item nor above it | See [before the first release](#before-the-first-release) |
| `Current branch is not marked as releasable` from `mrepo release`, or `The current branch is not releasable` from `mrepo release tag` | The branch does not match `release.branches` in `mrepo.json` | Switch to `main`. `mrepo release` lets you continue anyway, `mrepo release tag` does not |
| `Project … is not releasable by its own` | The item has no `version.json` | Continue with the offered item above it, or add the file with `mrepo new version` |
| `No changes have been detected, there is nothing to release.` | No commit has changed the folder of the item since the last release. After a prerelease, the tool looks for a change since the last stable release. For the root only `src` counts | Check the folder you are in |
| `The prerelease … is not in the history of this branch, so it does not count.` | The highest version is a prerelease of [another branch](#a-prerelease-of-another-branch), its tag is on a commit from before a squash or a rebase, or your local branch is behind | Run `git pull` first. Then check the offered version, and use `change version` when you want another one |
| `There are no changes since …` | You have typed another prerelease, and nothing has changed since the last one | Release it anyway, or pick `change version` or `abort` |
| `There are no changes which should affect the version.` or `There are only unknown changes` | All changes are harmless or unknown | Answer `y` to release anyway, then type the version |
| `There are already files in the staging area, please do the changes manually.` | Something was staged, so the tool has written the files without a commit | Commit them [by hand](#a-release-without-the-automatic-commit), or undo them, unstage your changes and start again |
| `No release commit has been found.` | No commit of the branch has a message in the form `release: release of Shop/v.1.1.0`. The release is not merged yet, it was reverted, or the title of the pull request replaced the message | Merge it and run `git pull`, or tag the commit [by hand](#a-release-has-no-tag) |
| `There is nothing to tag, the last release is already tagged as '…'` | The release that was merged last has its tag | Nothing, when it is the release you mean. Otherwise run `git pull`, or tag the commit [by hand](#a-release-has-no-tag) |
| `This command asks questions, and there is no terminal.` | The output or the input goes to a file or a pipe, or it is a pipeline | Use `--yes` or `--dry-run`, see [release from a pipeline](#release-from-a-pipeline) |

The messages of a [release without questions](#release-from-a-pipeline) say what to do.

The tool notices only staged changes of existing files. A staged new or deleted file becomes a part of the release commit without a message. Check `git status` before you start.

### Take a release back

Before the merge, close the pull request and delete the branch. After the merge, revert the release commit, and delete the tag if it exists:

```bash
git revert <release commit>
git branch -D release/Shop/v.1.1.0              # when it is still there, the next release crashes
git push origin --delete release/Shop/v.1.1.0   # when it is still there, the next push is rejected
git tag -d Shop/v.1.1.0
git push origin --delete Shop/v.1.1.0
```

- Everybody who already has the tag has to delete it too, with `git tag -d Shop/v.1.1.0`. Otherwise the tool still counts from it in their clone.
- The next release offers the same version again, with all changes. The revert is in its notes as an unknown change, so remove that line by hand.

`mrepo release tag` skips a release commit that was reverted. It knows this from the text `This reverts commit …`, which `git revert` and GitHub write into the message. Do not remove it.

## Limits

- **Fixes of old versions.** In a branch such as `support/1.x` the tool counts from the highest stable version of all branches too. After `2.0.0` on `main` it offers `2.0.1` there. Pick `change version` and type `1.0.1`. A prerelease on `main` does not count there.
- **Only tags.** Earlier releases are not read from the release commits, so a tag is always needed.
- **The whole repository needs a person.** `mrepo release --yes` releases only a workstead or a project.
