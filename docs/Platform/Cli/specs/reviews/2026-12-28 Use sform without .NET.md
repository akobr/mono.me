# Use sform without .NET: standalone builds, an npm package, and `sform run`

## Overview

`sform run <key> -- <command>` starts a program with the resolved configuration of a key as its environment variables, writes no value to a file or the output, and ends with the exit code of the program. `sform` can be built without .NET for Windows, Linux and macOS on x64 and arm64, as archives with checksums and as the npm package `@42for.net/sform`, and a workflow releases them. The documentation got a guide for Node and Python. The plan is [2026-12-28 Use sform without .NET](../2026-12-28%20Use%20sform%20without%20.NET.md) (Linear 424-336). All its phases were delivered on the branch `feat/424-336`, one commit each, followed by the fixes of the reviews (see 8).

Nothing is published yet: the first release waits for 424-330 and for the owner's steps in `src/Platform/Cli/standalone/README.md`.

## What Was Done

### 1. `sform run`

As planned, in `Commands/RunCommand.cs` and `Services/Processes/`. What differs from the plan:

- The list of refused names is in `Commands/Configuration/VariableRules.cs`, not `ReservedVariables.cs`, as it also checks the values (U+0000, 32,767 characters). `SFORM_*` is new in it, so `config export --github-env` refuses such names too: they would send a later `sform` elsewhere. `ENV`, which the plan allows, is allowed only as a word of letters, digits, `-` and `_`, such as `production`: an interactive `sh` runs the file that it names, and the commands in it. `sform run` also refuses the word when the current folder has a file of that name. A command that goes to another folder and starts an interactive `sh` there can still find one.
- The prepared command is in `ICommandLauncher.Pending`, not in a singleton `PendingCommand`: the launcher finds the program, prepares the start and keeps it. `Program` starts it once the host has ended (`EndRunCommandAsync`, `RunChildAsync`).
- `Program` decides by the arguments alone (`IsRunCommand`) whether the run is one of `sform run`, and gives its standard output away before anything can write to it: McMaster writes a hint to it while it parses.
- The unresolved values are found from a string that contains an `@`, not only one that starts with it, and also below an object binding (`$binding` `jsone` or `jlogic`): its result has other paths than the binding, so each string of the result is searched for the expressions of its `$context`, and compared with those that its `$definition` writes (`ConfigurationMasks.FindUnresolved`). An expression that `@config` copied from another value counts as well; the search follows the path of each call, as a mail address or an npm scope may look like the expression of any other value. `config export` shares this. `config get` keeps its rule that only a value that starts with `@` makes it read the effective document, so it does not warn of an expression inside a longer text.
- Withheld secrets stop a start only when the configuration has any. The API names the reason by the caller's rights (`X-2S-Secrets-Withheld`), also for a configuration without a secret, and a developer would have to sign in every 10 minutes for plain values. So `sform run` reads the effective document then, and starts when it finds nothing that a secret could be missing from. Below an object binding that gets an expression it cannot know, and refuses, unless the expression is only a field of an annotation or a copy of a plain value, and nothing in the result has an `@`: such a field may hold the expression of a pair, which the API evaluates in the result.
- In a terminal `sform` leaves `SIGINT` and `SIGQUIT` to the terminal, which sends them to every program in it. It cannot tell them from the ones that another program sends to `sform` alone (`kill -INT <pid>`), so those do not reach the command; `SIGTERM` does. When all three streams are redirected in a terminal, `sform` cannot see it and passes Ctrl+C on too, so the command may get it more than once. The documentation says both.
- The message about them names each reason, a pair that does not exist, a secret that the caller may not read and a copy by `@config`, because the API answers them alike.
- The search has limits, as the API does not say which bindings it left: without the header, a part of an expression that an object binding cut out (`split(key, '.')[0]`) looks like any text, and so does an expression that one object binding writes for another one to put into a longer text, or that a field of an annotation holds and an object binding passes on. The other way round, an object binding that gets the pair `@acme` cannot make a text with `@acme` in it, such as a mail address at `acme.com`: `sform run` refuses it.

### 2. Fixes a machine without .NET needs

As planned: `ProtectedTokenStore.Access` turns a missing `libsecret`, keyring or Keychain into a message with exit code `2` when a user signs in or asks for the account, where `sform` crashed; a call of the API goes out without a token there, as before. `CliPaths` keeps the state of a standalone build in the user's `.42for.net` folder, and `--version` prints the version of `sform` and of `2sInitDb` instead of the one of the Toolkit. In addition, a standalone build whose user has no home folder, as in a container that runs with the id of no user, asks for `SFORM_HOME`; it crashed before.

A Linux without OpenSSL, such as the slim images of Node, is new too. .NET ends the process at the first use of cryptography there, and the usage event is such a use, so even `sform --version` ended with a core dump. `Services/OpenSsl.cs` asks for an RSA object first, which .NET answers with an exception instead when it finds no OpenSSL: then telemetry and error reports stay off, and a request over https, a sign-in, a certificate or the encryption of a `hyok` value ends with a message that names the packages, and exit code `2`. The delimiters of `config export --github-env` are random UUIDs now, as the runner's own, which need no OpenSSL.

### 3. The standalone build

As planned, with three more scripts: `src/tools.mjs` (what the others share), `src/version.mjs` (the version, for the workflow) and `src/notices.mjs`. The last one writes `THIRD-PARTY-PACKAGES.txt`, which the plan missed: the executable holds 69 NuGet packages, and their licenses (MIT, Apache-2.0, BSD-3-Clause) ask for a notice next to it. The file names each package with its license and copyright, holds each license text once, and the files that the packages bring. A package under a license that the script does not know stops the build.

`src/npm.mjs --partial` packs the builds at hand, for a trial on one machine.

An executable is about 48 MB in its archive, and 119 MB on the disk. `EnableCompressionInSingleFile` would make it 54 MB on the disk, but not the download, which is compressed already (48.0 instead of 48.4 MB), and it starts a little later, so it stays off.

### 4. The npm package

As planned. The launcher asks `tty.isatty` for the terminal, not `process.stdin.isTTY`: that opens the stream, which makes the pipe that `sform` shares non-blocking, and a program that does not expect it loses output.

### 5. The release workflow

As planned, in `Platform.Cli-release.yml`. A package that npm has already is skipped only when it is the same file (its SHA-512), so the failed jobs of a run can run again, and a new run cannot mix two builds of one version. A pull request runs it when it changes the scripts or what the builds are made of. Its own check includes `actionlint`.

### 6. Tests

| Suite | Result on 2026-12-28 |
|---|---|
| CLI unit and process tests, Windows | 3,168 passed, 7 skipped (signals, and names and execute bits of Unix); 3,298 passed, 7 skipped on 2026-12-31 |
| CLI unit and process tests, Linux container without `libsecret` | 3,171 passed, 4 skipped (batch files, and the execute bits, which passed as a user other than root) |
| CLI process tests, Linux container with `libsecret` and no keyring | 33 passed, 1 skipped |
| Scripts and launcher (`npm test`), Windows and Linux | passed |
| Smoke test of the build and of the installed npm package | `win-x64` (the build), `linux-x64` (both, with and without OpenSSL) passed |
| The dotnet tool over https, by hand | the .NET of Nix and of Alpine passed; Alpine without its OpenSSL got the message |
| Self tests and coverage checks of the CLI automation tests | 153 passed; 155 on 2026-12-31 |
| Checks of the journeys, and of the admin UI's tests and the guide | 53 and 122 passed |

The eight automation cases `CFG-RUN-01` to `CFG-RUN-08` were case files only at first, as planned, because creating them in Testiny was the owner's step. The owner asked for it on 2026-12-29: they are the cases 578 to 585 of project `2SC` (the folder Run of Configurations), the case files name them, and the tests link these ids. They have **not** run against a platform: that needs the passwords of the CLI pool.

Instead, the built `sform.exe` was tried by hand against the real API on a throwaway local platform (Cosmos DB emulator, Lowkey Vault, Azurite). `sform run exe.northwind.invoicing.production -- npm run dev` got the merged values with the right secret and passed the exit code on; a set variable, `--override`, `--prefix` and a command without `--` worked; a machine without `Secrets.Read`, a machine that the project gives no secrets, a wrong key, a refused name and a missing pair started nothing. The secret was in no file of the user's folders.

The builds for arm64 and macOS cannot run on the machine this was written on. The workflow built and tried them on machines of their own on the pull request.

### 7. Documentation

As planned. Two more pages changed: `cli/github-action.md` (the refused names) and `platform/documentation/typescript-sdk.md`. The examples of the guide were run in containers with the Linux build, also as the first process of a container (`docker stop` reaches the app), with a read-only file system and as another user. Until the release, the pages say that the package is not there yet and how to build `sform` from the repository.

### 8. The reviews

Four reviews with several agents each, whose findings a second agent tried to refute, went over the branch, and then CodeRabbit's on the pull request.

The first one led to these fixes:

- `sform run` started an app whose object binding held the expression of an unresolved secret; the search in 1 is the answer to it.
- A failed start left text on the standard output, where a caller expects only the output of the command.
- The npm launcher made shared pipes non-blocking (4), and the archives had no notices of the packages in the executable (3).
- A second run of the workflow could mix two builds of one version on npm (5), and a dry run could cancel a release that waits for its approval.
- Nothing in the pipeline gave a Windows batch file its arguments, so the smoke test does it now, and `CFG-RUN-07` relied on a policy that the API refuses.
- The documentation did not name everything that `sform run` refuses, nor how to install `sform` before its release.

The second one went over those fixes and found that some of them refused too much:

- Withheld secrets stopped a start also when the configuration has none, and an `@` that a `$definition` writes itself, as in a URL or an e-mail address, counted as an unresolved secret. So did a resolved value that starts with `@` below an object binding.
- `sform RUN`, which McMaster takes as `run`, wrote its hint to the standard output.
- A dry run could cancel the tests of a release through their shared concurrency group; a run started by hand has a group of its own now.
- The documentation gave 90 days for a re-run of the failed jobs (GitHub allows 30), the wrong place of `app.config.json` for a dotnet tool, and the wrong reason for refusing names that differ only in case.

The third one looked at the last fixes of the second and at the fix for OpenSSL below:

- `sform run` started an app with the expression that `@config` copied from a bound value, and, without the header of the API, with one that an object binding had put in upper case.
- Withheld secrets still stopped a configuration without any whose `$definition` writes an `@` as text; what a `$definition` writes counts now only where another engine gets it.
- Without OpenSSL, `config export`, `kv reencrypt`, `kv get --private-key` and `kv set` of a `hyok` value ended the process, or said only that something failed.
- The check for OpenSSL first looked for the library itself, and missed it for the .NET of Nix, which has the path compiled in: every command over https would have been refused there.

The fourth one looked at the fixes of the third with the real binding engine:

- The search for copies compared with every expression of the document, so a configuration with the pair `@acme` was refused for the address `noreply@acme.com` or the text `@[\\@acme]`. It follows the calls of `@config` now, which also finds copies in a `$definition` and in a section that is put into a text as JSON.
  The new search was then compared with the binding engine on 120,000 random configurations, by an experiment that is not in the repository. It missed only the limits of 1 and sections that an object binding escapes or changes as JSON text, and refused too much only where a value holds the text of an expression of the same object binding.
- With withheld secrets a start was possible when a `$definition` writes an object binding of its own (`$$binding`).
- `kv get --private-key` asked for OpenSSL also for a pair that needs no decryption.

CodeRabbit's review of the pull request had 18 comments and one more in its summary. Each was checked against the code, and all but one led to a change:

- A text elsewhere in the document that equals an unresolved value hid it from the search. Only the texts of the binding itself, and those that it copies, count now. The comparison with the binding engine gave the same numbers as before on 120,000 random configurations.
- Withheld secrets stopped a configuration without any when an object binding gets a field of an annotation or a copy of a plain value.
- `ENV` could name a file or a command for an interactive shell (1). The comment asked to refuse the name; that would refuse `env: production` too, so the value decides.
- On Linux and macOS a program that only other users may start hid the next one on the `PATH`, and names with a backslash, a space at the end or a quote were not found.
- A version such as `1.2.3-..` passed the check of the scripts, `build.mjs --rid win-x64` could not pack on Linux and macOS, and two checks of the smoke test and one process test depended on the variables of the machine or passed without a successful run.
- The documentation: the `cmd` example printed the old value when it was typed in `cmd.exe`, the advice to retry a `3` did not leave out `sform run`, the guide did not say when to type `npx` nor where Node answers, and two pages said that the recordings of `sform run` go to Testiny.

The one without a change of the code is the `SIGINT` that another program sends to `sform` in a terminal (1).

A fifth review with agents went over these fixes and found two gaps in them, both fixed: with withheld secrets a start was possible when an object binding passes on a field of an annotation that holds the expression of a secret, and `ENV` could be the name of a file in the current folder, such as `rc.sh`. The binding engine then resolved 120,000 random configurations with and without the secrets, with such annotation fields among them: `sform run` started none whose two results differ.

The pull request's own checks found three more. Without a keyring every call of the API stopped with the new message, where it went out without a token before (2). `ProgramProcessTests.AnUnreachableApi_IsAServiceFailure` failed for it on the runner, which has no keyring, and passed on the machine this was written on. The code was fixed, not the test. And the npm package failed in `node:24-bookworm-slim`, which has no OpenSSL (2): the smoke test had passed there, as it sets `DO_NOT_TRACK`, and now has a check without it. The third was in the tests: on Linux the stand-in API of the process tests listened on its port once more while it closed, which a parallel test could have taken.

On 2026-12-29 the branch took the changes of `main`, and CodeRabbit read it again: `ZDOTDIR` was missing among the refused names, although every zsh runs the `.zshenv` of that folder first, as bash runs the file of `BASH_ENV`; `story config export --github-env` refuses it now too. The page for Node and Python named only step 2 of the quick start, and the values come from step 3. And "Nothing was started." can come from a `sform run` that the app calls itself, which the two pages about the exit codes now say.

Grok's review of the pull request read the commit `cb9b124`. Its points were checked against the code of 2026-12-29:

| Point | Verdict |
|---|---|
| `AnUnreachableApi_IsAServiceFailure` fails without a keyring | fixed before the review was read, in the code (above) |
| On Windows the app goes on when `sform` is ended by force | right, fixed: `Services/Processes/KillOnCloseJob.cs` holds the app in a job object that ends it with `sform`. When `sform` ends by itself, the limit is lifted first, so what the app leaves running goes on. Tried by hand with the npm package: with the launcher or with `sform` ended, no process is left. Linux and macOS have nothing like it that .NET could set, which the documentation says |
| The list of refused names misses loaders | right, fixed: the variables of glibc, OpenSSL, Python, PHP, Ruby, Bun, Deno and the profiler of the .NET Framework. `BUNDLE_*` and `GEM_*` are single names, as a section `bundle` or `gem` of a configuration makes such names too. A test pins the list, and the documentation says that only `--prefix` is sure |
| A dry run cancels the waiting tests of a release | fixed before the review was read |
| The actions of the release have movable tags | right, fixed: all are pinned to their commits. npm takes a trusted publisher only for a package that exists, so the README says how to move to it after the first release |
| A signal while `ChildProcess` is disposed | right, fixed |
| `--help` of the app is taken for the one of `sform` when PowerShell has dropped the `--` | right, fixed for the check of `Program` |
| `LibraryImport` instead of `DllImport` | not done: it needs unsafe code in the project, and the build is neither trimmed nor AOT |
| The app's end waits for the telemetry | not changed: the wait starts with the app and lasts 2 seconds at most, so only an app that ends sooner can wait for it |
| `HoldsExpression` takes an expression with a `-` after it as unresolved | not changed: what follows may be text that was put behind an expression, and refusing is the safe side |
| The launcher without `optionalDependencies` when it runs from the source | not changed: `npm.mjs` always writes them, and the source is no way to run it |
| `EnableCompressionInSingleFile` | measured, stays off (3) |
| A variable `CD` in the configuration and the `%cd:~,%` of `BatchCommandLine` | tried with an empty value, a plain one and one with `%`, `"` and `&`: the arguments arrive as they are; the comment says so |

CodeRabbit answered that the process test with the variable `MODE` had only got another name that a machine may have. It was right, and not only for that test: with all the names of the tests set on the machine, five process tests failed. `SformProcess` takes these names out of the environment now.

On 2026-12-31 CodeRabbit had four new comments, and every point of Grok's review was checked once more against the code: agents tried each one, and another agent tried to refute what they found.

| CodeRabbit's comment | Verdict |
|---|---|
| The check for `--help` in `Program` takes the word after any option for its value, so `run <key> --override node --help` counts as the help of `sform` | right, fixed: only `--prefix`, `-p`, `--projectKey`, `-v` and `--view` take the next word, and a test compares them with the options of the command. The app always got its arguments; only the message of an `sform` that could not start itself went to the standard output |
| `cmd.exe` drops inherited variables of more than 8,191 characters, so `sform run` should refuse them for a batch file | not done, the claim is wrong for today's Windows: on Windows 11 a program behind a batch file, `npm run` and `npm exec` got values of up to 32,759 characters whole, and environments of 500 KB. Microsoft's article, written for Windows 7 and Server 2012 R2, says otherwise. Only what `cmd` itself writes for `%NAME%` and `!NAME!` is empty, which the documentation says now |
| The failed jobs of a release can run again for 30 days, but the builds are kept for 7 | right, fixed: a release keeps them for 30 days |
| `CLAUDE.md` says that the check of a pull request runs the unit tests of the CLI | right, fixed: they have their own workflow |

Grok's points hold as the table above says, but four of the fixes had gaps, which are closed now:

- The job object also ended what has no part in the terminal. When somebody closed the terminal window, Windows ended `sform` before it could lift the limit, and a browser or an editor that the app had opened was ended with it. `ChildProcess` lifts the limit when Windows tells it of the closed window. A self test closes a pseudo console with `sform run` in it, and fails without the fix.
- Ruby has more names for the same: `BUNDLER_SETUP` names a file that every start of Ruby runs, `BUNDLE_CONFIG` comes before `BUNDLE_USER_CONFIG`, and `RUBYGEMS_GEMDEPS` names the Gemfile that the command of an installed gem, such as `rake`, runs without `BUNDLE_GEMFILE`. With `BUNDLE_USER_PLUGIN`, `GEMRC` and `BUNDLE_MIRROR__*`, which decide what an installation of gems loads and from where, they are refused now. Each was tried with Ruby 3.4.
- The tests that a release calls still had actions with movable tags. They have no secret, but run in the run that publishes. They are pinned too.
- The steps to npm's trusted publishing in the README missed three rules of npm: a new trusted publisher ends after two days without a release, it may only stage a package unless `npm publish` is allowed, and a token needs the bypass of the second factor, which npm plans to end for publishing on 2027-02-28.

These checks found two more. A copied expression with a letter, a digit or `_` right behind the call, such as `@[@config("/name")_db]`, was not found, and the app started with it. It is found now where the call has a plain path. Behind a filter or a computed path `sform` cannot know what was copied, and a search for every expression refused a mail address at `acmecorp.com` next to the pair `@acme`, so the limit stays there. The binding engine resolved 80,000 random configurations for a comparison with the search as it was: it finds 4,436 more expressions, all of them right, and has lost none. And the documentation did not say that a word in `ENV` may still be the name of a file in the current folder.

CodeRabbit read these fixes and had three small comments, all done: an expression inside JSON text that `uppercase()` changed was not found, the new self test failed with an apostrophe in the path of the temporary folder, and a terminal closed in the milliseconds of the start could miss the job object.

All 28 threads of CodeRabbit were then checked once more against the code. Most fixes and answers hold. These did not:

- The last fix for the closed terminal was wrong. The handler waited until the app was in the job object and then lifted the limit, also for an app that was only starting, so that app stayed behind: in 40 of 40 closes during the start. `ChildProcess` lifts the limit only for an app that has started. 2 of 40 stay behind now: the terminal was closed about a millisecond after the start, when `sform` took the app for started but the app had not joined the terminal, so nobody told it. CodeRabbit proposed to look at the state when the close arrives, not when the handler has the lock. That made no difference (12 and 11 of 136 closes around that moment), so it is not done.
- `ENV` needs no attacker who places a file: `deploy`, `gradlew` or `Makefile` may be in the folder already, and the configuration only has to name it. `sform run` looks for the file now. In 1,500 popular repositories no file in the root folder had the name of an environment, but 640 had such a folder, so only a file counts.
- `PS0`, `PS1` and `PS2` were not refused, although an interactive shell runs the commands in them, as in `PS4`. `XDG_CONFIG_HOME` does for fish and git what `ZDOTDIR` does for zsh. All four are refused.
- The search for unresolved values missed an expression below an object binding when its `$definition` writes a letter, a digit or `_` right behind the value, such as `${tenant}_db`. It knows these texts now. On 45,000 random configurations, compared with the binding engine, the starts with an unresolved expression fell from 1,745 to 51, and no expression that it found before is lost. The price is 130 more refusals of a text that only looks like an expression (898, 768 before), all where the `$definition` writes the very text that follows the look-alike. The 51 had two values directly behind each other in the middle of a text (`x${b}${a}`). CodeRabbit asked for them too: when a `$definition` puts values together, a key of two parts or more counts with any text behind it. On 45,000 configurations with more of these, 301 missed expressions became 0, none is lost, and 78 more look-alikes are refused, all of them `@db.passwords.example.com` next to the pair `@db.password`.

`kill -INT` in a terminal stays a limit. Always passing it on gives an app each Ctrl+C twice, and three or four times below `npm run` where `sh` is bash. A look at the foreground process group fails when the first process of the job has ended, and a second process as a witness costs one or two processes for each start. `yarn run` and `dotnet run` have the same limit.

### Left for later

- The API could name the bindings that it left unresolved, for example in a header. `sform run` would not have to search for them, and the limits in 1 would be gone (424-574).
- The first release (424-330, the environment `prod.42.Platform.Cli` with its secret `NPM_TOKEN`).
- The executables are not signed or notarized; the documentation says what Windows and macOS ask.
- The message about a missing keyring is the one of AuthKit sessions. Entra ID on a Linux without a keyring was not tried; the file store (`SFORM_HOME` with `SFORM_TOKEN_STORE=file`) covers both.
- The first run of the cases of `sform run` against a platform.
