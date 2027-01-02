# Release without questions

Issue [424-181](https://linear.app/424fun/issue/424-181), work item W1 of [424-623](https://linear.app/424fun/issue/424-623). Paths are relative to `src/Monorepo/Cli/`.

## Problem

A pipeline cannot release anything:

- **`mrepo release` has nine questions and no option to answer them.** Two of them are always asked.
- **It needs a terminal.** Without one it crashes on Windows, and on Linux its lines are blank.
- **The exit codes do not help.** "No changes" ends with 40, the same code as a person who says no.
- **It writes files before its last checks.** A release that stops late leaves changes behind.
- **It does not notice an old `main`.** On a `main` that was 300 commits behind it offered a wrong version without a warning.
- **It never pushes,** and the tag needs a second command, which asks too.

### Decisions of the owner

From the issue:

| Question | Decision |
|---|---|
| The version cannot be worked out | Use the value that was passed in. Without one, fail |
| Push, or open a pull request | An option decides. The default is a direct push |
| Identity and credentials | The ones of the `gh` tool if possible, or the usual ways |

From the study 424-623:

- With `--yes` the command refuses the whole repository, and every folder without its own `version.json` (C8).
- It stops when the local and the remote branch differ (C7).
- `--version` releases also when there are no changes (C30).
- It does not overwrite existing notes (C29).

## Current State

`src/Commands/Release/ReleaseCommand.cs`:

| Lines | What happens |
|---|---|
| 88, 108, 167, 187, 194, 249, 338, 403 | The questions. |
| 154-158 | No changes: exit code 40. |
| 199-213 | The names of the tag, the branch and the notes. The same code is in `ChangeVersion`. |
| 216-235 | Calculates the versions of all projects below, only for the preview. It takes most of the time in a big workstead. |
| 335-372 | Writes `version.json` and the notes, then calls `PrepareInGit`. |
| 374-399 | Creates the branch and the commit with LibGit2Sharp. |

`src/Commands/Release/TagCommand.cs` takes the newest commit that starts with `release:` and cuts off 19 characters:

- It crashes at `release: 2.0`, and at ` (#12)` after a squash merge ([424-509](https://linear.app/424fun/issue/424-509)).
- After a merge commit it can find an older release, and it gives up after 200 commits ([424-577](https://linear.app/424fun/issue/424-577)).

Other parts that matter:

- **Output.** The trigger commands already work without a terminal. `BaseTriggerCommand` writes plain lines, and errors as annotations in GitHub Actions.
- **`Triggers/Planning/ReleaseCommit.cs`** reads the item from the message of a release commit. It accepts ` (#12)`.
- **Nothing in `mrepo` talks to a server.** LibGit2Sharp can push, but it does not know the credentials that `git` has: no credential helper, no SSH agent, no header of `actions/checkout`.

Checked with git 2.49 on a local bare repository:

- `git push --atomic origin <commit>:refs/heads/main <commit>:refs/tags/Shop/v.1.0.0` works for a commit that no local branch has. When `main` has moved, neither of the two gets there.
- `git -c user.useConfigOnly=true var GIT_AUTHOR_IDENT` gives the identity from the settings and the environment variables. It fails when there is none.
- `git switch -c` fails before it changes anything when the branch exists or another one is in the way.

Three issues are worked on at the same time in their own branches: staged files ([424-507](https://linear.app/424fun/issue/424-507)), an existing release branch ([424-578](https://linear.app/424fun/issue/424-578)) and the output without a terminal ([424-211](https://linear.app/424fun/issue/424-211)). They change `ProcessReleaseAsync`, `PrepareInGit` and the console of the toolkit. This plan leaves these places alone.

## Proposed Changes

### 1. The options

```text
mrepo release
  -y|--yes              Ask nothing, and release. Refuse when an answer is missing.
  -n|--dry-run          Ask nothing. Check everything and show the release, but change nothing.
  --version <version>   Release this version.
  --publish <how>       push (the default), pr or branch.
  --remote <name>       The remote to push to, by default origin.

mrepo release tag [<tag>]
  -y|--yes              Ask nothing. Create the tag and push it.
  -n|--dry-run          Show what would be tagged, but change nothing.
  --remote <name>
```

| `--publish` | Commit | What gets to the remote | Your clone afterwards |
|---|---|---|---|
| `push` | on the current branch | the branch and the tag, both or none | has the commit and the tag |
| `pr` | on `release/<tag>` | this branch, and a pull request opened with `gh` | not changed |
| `branch` | on `release/<tag>` | nothing | the new branch is checked out |

`branch` is what the command does today after `y`. The study needs it: a person edits the notes before the pull request.

- **Without `--yes` and `--dry-run` the command asks, as today.** In this case `--version` answers the questions about the version, and the menu still comes. `--publish` and `--remote` are refused, because the questions decide.
- **Without a terminal and without these options** the command stops before the first question, says which option to use, and ends with 2.
- **`createReleaseBranch` in `mrepo.json` stays as it is.** It changes only the preview.

### 2. Nothing is written before the release is sure

The order is turned around. The release commit is created as an object in the git database, without touching a branch or a file:

1. Calculate the release and do all checks.
2. Create the commit: the tree of the last commit, with the new `version.json` and the notes.
3. Push it. For `branch`, `git switch -c` takes it.
4. Only then move the local branch, with `git merge --ff-only`, and create the local tag.

So a refused push leaves the clone as it was, and the same command can run again. There is nothing to take back. Uncommitted changes in other files stay where they are, and they cannot get into the commit.

The interactive way keeps its own code for this, see "Not part of this plan".

### 3. The checks

In this order. All of them run in a dry run too.

| # | Check | Exit code |
|---|---|---|
| 1 | The options make sense, and `--version` is a version | 2 |
| 2 | The folder is a workstead or a project with its own `version.json`. The message names the item above that has one | 3 |
| 3 | The branch matches `release.branches`. A detached `HEAD` does not | 3 |
| 4 | The clone is complete, not shallow | 2 |
| 5 | Nothing is staged, and `version.json` has no uncommitted change | 2 |
| 6 | The remote branch is at the same commit as the local one, and the remote has no release tag of the item that is missing here. With `branch` it is skipped when there is no such remote | 2 |
| 7 | There is something to release, see part 4 | 42 |
| 8 | The version is known, and higher than the last release of this branch | 2 |
| 9 | There is no such tag, here or on the remote, and no release commit for it | 2 |
| 10 | The notes file does not exist | 2 |
| 11 | The release branch can be created: here for `branch`, on the remote for `pr` | 2 |
| 12 | Git knows a name and an e-mail | 2 |
| 13 | For `pr`: `gh` is installed, signed in, and sees the repository of the remote | 2 |

The remote is only read, with one `git ls-remote`.

### 4. The version

`--version` wins. Without it:

| Since the last release | Result |
|---|---|
| A breaking change, a feature or a fix | The next version, as today |
| No changes | 42 |
| Only harmless changes, or harmless and unknown ones | 42. The message has the number of unknown changes |
| Only unknown changes | 2. Nobody can say what they mean |

And these cases always need `--version`, so they end with 2:

- **The first release.**
- **The last release is a prerelease**, and there is a change that matters. `2.0.0-beta.1` can be followed by `2.0.0` or by another beta. Today the command offers the final version and a person confirms it. A pipeline that runs after every merge would end a beta by itself. The message has the final version, ready to copy. Without a change that matters it is 42.
- **The last release is not in the history of the branch**, for example `2.0.0` in a branch `support/1.x`. The calculated `2.0.1` would be wrong there.
- **The last release commit of the item has no tag yet.** Its changes would be released again. The message names `mrepo release tag`.

With `--version` the command releases also without any change. The notes then have only their header.

### 5. Credentials and identity

`mrepo` starts the installed `git`, so everything that works for `git push` works here too: a credential helper, an SSH key, the token of `actions/checkout`, or a header in the settings.

**The sign-in of `gh` is used too, without a setup.** `mrepo` adds `gh auth git-credential` as the last credential helper, only for its own calls. Git asks it when nothing else has an answer. So `gh auth login` on a computer, or `GH_TOKEN` in a pipeline, is enough for an HTTPS remote.

No program can ask: the input is closed, and `GIT_TERMINAL_PROMPT=0`, `GCM_INTERACTIVE=never`, `GH_PROMPT_DISABLED=1` and an empty `core.askPass` are set.

The identity comes from `git var`: `user.name` and `user.email`, or `GIT_AUTHOR_NAME` and its siblings. `mrepo` does not make one up.

### 6. The pull request

`gh pr create` with the repository of the remote, the release branch, the current branch as the base and the title `release: release of Shop/v.1.1.0`. The title is the message of the commit, because GitHub offers it for a squash.

The body is short: what is released, where the notes are in the pull request, and that the message must stay. The notes themselves are not copied, because they can be longer than GitHub allows, and a text such as `@types/node` would notify somebody.

When the branch is pushed but `gh` fails, the command ends with 2 and prints what is missing. It does not delete the branch.

### 7. `mrepo release tag`

Both ways, with and without questions, use one new search:

- **Only `release: release of <tag>` is a release commit**, with an optional ` (#12)` at the end.
- **The newest one is found by the order of the history**, without a limit.
- **A release commit that was reverted later does not count.** Git writes `This reverts commit <id>` into the message.

This also solves 424-509 and 424-577.

With `--yes`:

1. The branch is releasable, otherwise 3. The clone is complete, otherwise 2.
2. Take the release commit of `<tag>`, otherwise 2. Without `<tag>` take the newest one. None: 42.
3. The commit is in the remote branch, otherwise 2. A tag for a commit that nobody else has would be useless.
4. The remote has the tag at this commit: 42. At another commit, here or there: 2.
5. Push the tag, then create it in the clone. A correct tag that exists only here is pushed.

The question without `--yes` stays, and so does its `git push` line.

### 8. The exit codes

| Code | For a pipeline |
|---|---|
| 0 | Done: released, the pull request is open, or the dry run found a release |
| 42 | Nothing to release, or nothing to tag |
| 2, 3, 1 | Failed: wrong input or state, wrong place, a crash |
| 40 | Only when a person says no |

"No changes" moves from 40 to 42 with questions too.

An open pull request is 0 and has no code of its own. The caller has asked for it with `--publish pr`, and every other code stops a step in GitHub Actions.

### 9. The output

Plain lines on the standard output, as in the trigger commands. Errors go to the standard error, or become annotations in GitHub Actions. Every text from a commit goes through `LogText`.

```text
Release of workstead Shop
  Branch:        main
  Last release:  1.0.0
  Changes:       0 major, 1 minor, 1 patch, 1 harmless, 0 unknown
  Version:       1.1.0
  Version file:  src/Shop/version.json
  Notes:         docs/Shop/release-notes/1.1.0.md
  Tag:           Shop/v.1.1.0
  Publish:       push main and the tag to origin

Released Shop/v.1.1.0 at commit c6227ac.
```

A dry run also prints the notes, and ends with `Dry run: nothing has been changed.`

### 10. Code

New:

- **`src/Processes/`**: `IProcessRunner` and `ProcessRunner`. Starts a program with a list of arguments and returns its exit code and output. `ProcessNotFoundException` when it is not installed.
- **`src/Git/GitCommandLine.cs`**: the calls of `git`, with the settings of part 5. It removes a password in a URL from every message.
- **`src/Git/GitHubCommandLine.cs`**: the calls of `gh`.
- **`src/Git/RemoteRefs.cs`**: the branches and tags of `git ls-remote`.
- **`src/Git/ReleaseCommits.cs`**: the search of part 7.
- **`src/Commands/Release/Unattended/`**: `UnattendedRelease` and `UnattendedTag` with the flows, `ReleaseCommitBuilder`, `ReleasePublishing`, and `ReleaseRefusedException` with a message and an exit code.
- **`src/Commands/Release/ReleaseHistory.cs`**: what the interactive way and the new one share, moved out of `ReleaseCommand`: which releases count, and the changes since them.
- **`src/Triggers/Output/PlainOutput.cs`**: the lines and the errors, moved out of `BaseTriggerCommand`.

Changed:

- **`ReleaseCommand.cs`**: the options, the check for a terminal, `--version`, and 42 for no changes.
- **`ReleasePreview.cs`**: calculates the names of the tag, the branch and the notes from the item and the version.
- **`ReleaseHelper.cs`**: creates the text of `version.json` without writing it.
- **`TagCommand.cs`**, **`GitHistoryService.cs`**: the new search replaces `FindFirstCommit`.
- **`Triggers/Planning/ReleaseCommit.cs`**: reads the tag from a message.

### 11. Tests

On a real git repository with a real bare remote. Only `gh` is replaced.

- Each way to publish: the files of the commit, the refs on both sides, the state of the clone, uncommitted files of somebody else, and no question.
- Each check of part 3 and each row of part 4: the exit code, the message, and that nothing has changed on both sides.
- `main` moves between the check and the push: neither the commit nor the tag gets there, and the clone stays as it was.
- The dry run changes nothing and starts nothing that writes.
- `--version` with questions, and that `mrepo --version` still prints the version of the tool.
- The messages of 424-509, the histories of 424-577, more than 200 commits, a reverted release, and the tag after a merge commit, a rebase and a squash.
- No password in a message.
- The built tool as a process of its own, with redirected streams: a release, nothing to release, a failure, and the command without `--yes`.

Then a run of the built tool, with a repository on GitHub if the owner agrees. Otherwise the review says what was not tried.

### 12. Documentation

- **`docs/Monorepo/releasing.md`**: a new chapter about a release from a pipeline, with the options, the checks, the credentials, the exit codes, and examples for GitHub Actions: a direct release, and a pull request with the tag after the merge. The places that say "it cannot run in a pipeline" and "it never pushes" change, and so do the tag and the messages.
- **`docs/Monorepo/mrepo-cli.md`**: the options, the exit codes, and the differences of the published version.
- **`docs/Monorepo/mrepo-json.md`**, **`docs/Monorepo/triggers.md`**: short links where it helps.
- **`docs/42for.net/monorepo/road-map.md`**: the item is done.

The example says that a push with the token of GitHub Actions starts no other workflow.

## Phases

1. The release: parts 1 to 6, 8 and 9, with tests.
2. The tag: part 7, with tests.
3. The documentation.

## Not part of this plan

- **The interactive way writes and commits as today.** 424-507 and 424-578 change it right now. It can move to the way of part 2 later.
- **Themed output without a terminal** (424-211). The new ways do not need it.
- **Release commits as the source of releases** ([424-206](https://linear.app/424fun/issue/424-206)), the new format of the notes with a draft mark, and the base of a release: W2 and W3 of the study.
- **JSON output.** The study has it for later. The tag at `HEAD` says what was released.
- **The whole repository with `--yes`.** C8 refuses it, because a wrong folder would release everything. It can still be released with questions.
- **The workflow that publishes `mrepo` itself**: W5.

## The second opinion

The plan of CodeRabbit in the issue was used for ideas. This plan differs in these points:

| CodeRabbit | Here | Why |
|---|---|---|
| Exit code 43 for an open pull request | 0 | See part 8 |
| No changes is 42 also with `--version` | Releases it | C30 of the study |
| The whole working tree has to be clean | Only the staging area and `version.json` | Other files cannot get into the commit, and a build leaves files behind |
| Take changes back after a failure | Write only after the push | Nothing to take back |
| The commit in a local branch, then push | A commit without a branch | The same |
| `gh auth setup-git` as a step of the user | `mrepo` uses `gh` by itself | The owner asked for it, and the settings of the user stay as they are |
