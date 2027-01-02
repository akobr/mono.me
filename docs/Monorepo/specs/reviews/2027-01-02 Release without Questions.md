# Release without questions

## Overview

This review covers [the plan](../2027-01-02%20Release%20without%20Questions.md) for issue [424-181](https://linear.app/424fun/issue/424-181), delivered in its three phases. `mrepo release --yes` now releases a workstead or a project without a person: it works out the version, writes the notes, creates the commit and the tag, and pushes both. `mrepo release tag --yes` tags a release after its pull request. This also solves [424-509](https://linear.app/424fun/issue/424-509) and [424-577](https://linear.app/424fun/issue/424-577).

**What to know before the merge:**

- **No release was pushed to GitHub yet, and no pull request was opened by the tool.** All releases of the tests go to a local repository. Against GitHub only the dry run was tried, with the real history.
- **The example workflows were not run.** They need a published version of the tool with these options.
- **"No changes" ends with 42 and not with 40**, with questions too.
- **Without a terminal the old command stops with 2 before its first question.** Before, it went on until one of its questions failed.
- **A release pull request should be merged before other changes of the same item.** After a squash or a rebase, a change that came in between counts as released, and the notes do not have it. The guide and the text of the pull request say so.

## What Was Done

### 1. The options

As planned.

- **Addition: the options of `release` count before `tag` too.** `mrepo release --dry-run tag` created a tag, because the parser gives the option to the first command. `--version` and `--publish` are refused there.

### 2. Nothing is written before the release is sure

As planned, in `ReleaseCommitBuilder.cs` and `UnattendedRelease.cs`. `--publish branch` uses `git switch --no-track --create`.

- **Addition: a hook that fails after the switch is no failure.** The branch is ready then, so the text of the hook is shown and the command ends with 0.

### 3. The checks

As planned, in `ReleaseChecks.cs` and `UnattendedRelease.cs`, with these additions:

- **A release tag at another commit than on the remote** stops the release, not only a missing one.
- **More than one push URL of the remote** is refused. Git pushes to one after another, so the release could end in only some of them.
- **The refs are read from the repository of the push**, when the remote has another URL for it.
- **A link or a submodule** in the path of the notes, or `version.json` as a link, is refused. The release commit would replace it without a word.
- **A repository without a commit** has a message of its own.
- **A name in the way** is found also when it is a part of the new one. Git cannot have the branches `release` and `release/Shop/v.1.1.0`.

### 4. The version

As planned.

- **Addition: a merge commit without a change of its own is not unknown.** After the merge and the tag of a release pull request, the next run ended with 2. Now it ends with 42. The same merge done again by LibGit2Sharp shows if somebody has changed something in it. A merged fix that only another branch has released, such as 1.0.1 after 2.0.0, still needs `--version`.
- **Addition: a prerelease that came to the branch by a rebase or a squash** has its tag on another commit, so the tool asks for `--version` and not for a tag.

### 5. Credentials and identity

- **Deviation: `gh` is asked only in a second try**, when git has no sign-in or its user name and password are not valid, and then it is the only credential helper. The plan had it as the last helper of the list. Git gives a sign-in that has worked to all helpers, and most of them save it. So the token of `gh` would have got into the credential store of the user, even in a dry run.
- **Addition: the tokens for GitHub Enterprise** go only to the server in `GH_HOST`. `gh` gives them to every server that asks.
- **Addition: SSH runs in its batch mode** (`GIT_SSH_COMMAND`), so it does not ask about an unknown server. Only OpenSSH, because the options of other programs are not known.
- **Deviation: `GIT_ASKPASS` stays when a pipeline has set it**, because Jenkins gives its credentials this way. The one of VS Code is turned off.
- **Limit: a valid sign-in that may not push is not replaced**, and neither is the token that `actions/checkout` has saved.

### 6. The pull request

As planned.

- **Limit: the URL of the remote needs the real name of the server.** `gh` does not know an alias from the SSH settings. The message says it.

### 7. `mrepo release tag`

- **Deviation: the last release is the one that got to the branch as the last one.** The plan used the order of `git log`, which goes by the dates of the commits. A release can wait in its pull request while another one is created and merged, and then its date is older.
- **Addition: a reverted merge takes its release away too.** `git revert -m 1` names only the merge commit.
- **Addition: a merge commit with the message of its release does not get the tag**, but the release commit that it has brought in. GitHub can give the title of the pull request to the merge.
- **Addition: a warning names the other releases that have no tag yet.** One run tags only the last release, and a push can have two of them.
- **Addition: a tag with a message is pushed as it is**, and not as a plain tag with the same name.

### 8. The exit codes

As planned.

- **Addition: Ctrl+C and the signals `SIGTERM` and `SIGHUP` end with 40**, as Ctrl+C does in `mrepo trigger history`. The programs that were started are stopped too. During a push nobody knows if it got through, so the message says where to look.

### 9. The output

As planned. The line of `version.json` also shows the old and the new version, and `Pushing to 'origin'...` comes before the push, because a hook can take a while. Of a long error the first 4 and the last 12 lines are shown, with what a hook wrote.

### 10. Code

As planned, with other names and some more types:

- `ReleaseStoppedException` instead of `ReleaseRefusedException`, because "nothing to release" is no refusal.
- `ReleaseBasis` is the result of `ReleaseHistory`, `ReleaseRequest` has the options, `UnattendedOperation` turns every end into a message and an exit code, and `ReleaseChecks` has what the release and its tag share. `BranchHistory` has the commits in the order in which they got to the branch.
- **`ProcessRunner` looks for a program only in the folders of `PATH`.** By the name alone, .NET and Windows look into the current folder first, and that one is in the repository.
- `.gitignore` has an exception for `src/Monorepo/Cli/test/Commands/Release/`. The rule for build folders hid the new tests.

### 11. Tests

As planned, and every point of [the code review](#after-the-code-review) has its test. The tests use neither the git settings nor the identity of the machine (`GitEnvironment.cs`).

### 12. Documentation

As planned. `CLAUDE.md`, `features.md` and `docs/42for.net/cli/mrepo.md` have the new way too.

- **The workflow for the tag does not say `ref: main`.** With it, two runs after each other could both see only the second release.

## After the code review

The code was reviewed in three rounds by several reviewers, and another one tried to refute each finding. The third round checked only the fixes of the second one. What was found is fixed and described above, and the most important points are:

- **The token of `gh` got into the credential store of the user**, even in a dry run. Now `gh` is asked only in a second try, as the only helper.
- **A submodule or a link in the path of the notes was replaced** by a folder, without a word.
- **The run after a merged release pull request ended with 2** instead of 42.
- **`mrepo release tag` could miss a release** that was merged last but created earlier, and tag one whose merge was reverted.
- **`mrepo release --dry-run tag` created a tag.**
- **On Windows, a `git.exe` in the repository was started** instead of the installed one.
- **After Ctrl+C the push went on**, and the command ended with 0. The same happened on Linux with `SIGTERM`, which a cancelled pipeline sends.
- **SSH could still wait for an answer**, with the OpenSSH of Windows and with `GIT_SSH`.
- **A release that was taken back got its tag again**, when its merge commit had the title of the pull request.
- **A tag was lost when two release pull requests were merged shortly after each other**, in the example workflow.

Found by CodeRabbit in the pull request, and fixed:

- **A push that failed was always reported as "nothing has been released".** The connection can break after the remote has taken the release. Now the tool looks at the remote after a failed push. When the release is there, it goes on, and when the remote cannot be read, the message says so.
- **`release tag` could believe an old state of the remote.** When the clone does not know the last commit of the remote, the tool now gets it, without a change of a branch or a tag.
- Ctrl+C before the start of the command waited for 10 seconds.
- After a release that the clone could not follow, the hint is `git merge --ff-only <tag>`. It works for a fork too.
- The tests do not use variables such as `GIT_DIR`.

Found by CodeRabbit, and not changed:

- **Relative folders in `PATH` stay there for `gh` and `ssh`.** Hooks of the user can need them, for example `node_modules/.bin`.
- **`-o BatchMode=no` in the SSH command of the user wins.** Somebody has written it on purpose.
- A hook that leaves a program running in the background can hold the command. The program keeps the output open.
- After a stop in the middle of a push, the next `release tag` does not create the missing tag in the clone. `mrepo release` then says to get the tags.
- Somebody else can push the same tag at the same moment, at the same commit but with another message. The command then ends with a success, because the release has its tag. A tag with another message counts as the same one everywhere else too.

Found by Grok in the pull request, and fixed:

- **After the push, a problem with the tag of the clone ended as a crash**, and the command did not say that the release is out. The `git fetch` of an editor is enough for it, because it can get the new tag first. Now this is a success, and when the clone cannot have the tag, the message says how to create it.
- **`--publish` took values that are none**: `0`, `push,pr`, and an empty text, which an empty variable of a pipeline gives. `0` and the empty text pushed to the current branch.
- **Two open release pull requests of one item could end in a wrong release.** With the version `1.0` in `version.json` they have no conflict, so both can be merged. When `1.0.1` is squashed after `1.1.0`, its commit has the feature of `1.1.0`, and `release tag --yes` gave it the tag. Now it refuses a release that comes after a higher one. `release tag` with questions does not check it. The guide says to merge only the newest one, and not to start that workflow after every merge.
- **A merged release without its tag was not always named by the next release.** In a branch such as `support/1.x` the message was about the higher release of `main`, and with `--version` there was none. Now the first case names the tag, and the second one writes a warning.
- `--publish branch` did not read any remote when the one of `--remote` was not there, for example after a typo. Then the message "only its tag is missing" could be wrong. Now only a clone without any remote goes on.
- The guide says that the release commit is not signed.
- The help of `--publish` and `--remote` names `--dry-run` too.

Found by Grok, and not changed:

- **A password in a separate push URL is in the arguments of `git ls-remote`**, and other users of the computer can see it there. The same is true for every `git push origin`: git starts `git remote-http origin <URL with the password>` itself. The proposed way, a remote in the variables `GIT_CONFIG_*`, shows it too. Both were tried on Linux.
- **`--publish pr` does not look for another open release pull request.** A check for any branch `release/<item>/v.*` would stop every release after a merged branch that nobody has deleted, and it would mix the releases of `main` and `support/1.x`.
- **The workflow of the tag stays green when other releases have no tag.** It writes a warning with their names, and the next `mrepo release --yes` of such an item stops with the command to run. To create all of them without a question is too much, because a tag can start a build and a publishing. An option for it would be a new feature.
- With two releases of the same item in one push, such as `1.0.1` and `1.1.0`, only the first run names the missing tag `1.0.1`. After that, `1.1.0` is the last release, and nothing is released twice.
- The message "only its tag is missing" was said to be wrong when the tag is at another commit. This case is refused before it, with another message.

Three reviewers then tried to refute these decisions and the fixes. The fixes about two open pull requests, the name of a missing tag and `--publish branch` come from that.

Not fixed, because it is older than this change or needs a very unusual repository:

- After a rebase of a release that has its tag already, `release tag --yes` fails on every push until the next release, because the tag is at another commit.
- With a fork as the push URL, the hints `git fetch --tags origin` and `git pull` read the other repository. The guide says it.
- With `url.<mirror>.insteadOf` and `pushInsteadOf` of the same URL, the checks read the mirror.
- After an unknown change and then more than 200 merges, `mrepo release --yes` can say that there is nothing to release. The report has only 200 commits without a type.
- `mrepo release` crashes when a tag such as `Shop/v.notes` points to a file and not to a commit.
- A clone with `--filter=tree:0` ends with 1, because LibGit2Sharp cannot load the missing objects.

## Checks

- **Tests:** 1,101 on Windows, 1,098 passed and 3 skipped, the same 3 as before. 266 of them are new. They pass on Linux too, in the pull request.
- **Dry run with the real history and GitHub:** `release --dry-run` in `src/Monorepo` offers 1.2.0 in 1.8 s, and `release tag --dry-run` ends with 42 in 1.5 s, without a warning.
- **Sign-in:** with a local HTTP server and a stand-in for `gh`: a good, a wrong and an old saved password, and no password. Nothing was saved. SSH with an unknown host fails in less than a second.
- **Stopping:** Ctrl+C at eight moments on Windows, `SIGTERM` and `SIGHUP` in Docker with .NET 10, also `SIGTERM` to all processes at once. Always 40, nothing on the remote, and no process left.

Not tried:

- a push and a pull request on GitHub, and the example workflows,
- macOS.
