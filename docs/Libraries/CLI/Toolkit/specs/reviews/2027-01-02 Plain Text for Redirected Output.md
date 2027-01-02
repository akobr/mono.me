# Plain text for redirected output

## Overview

The review of [424-211](https://linear.app/424fun/issue/424-211), which executes the whole plan of [2027-01-02 Plain Text for Redirected Output.md](<../2027-01-02 Plain Text for Redirected Output.md>). The console of the CLI toolkit now writes plain text when the standard output goes to a file, a pipe or a program. `mrepo` no longer crashes there on Windows, and a table that is redirected from a terminal has one line per row, in `mrepo` and in `sform`. `sform` lost its own copy of this code. CI runs the built tools with captured output on Windows.

What to know before the merge:

- **`sform … > file` from a terminal looks different**: one line per row, without padding, up to 250 characters wide instead of the width of the terminal. Before, the rows of a table were joined into one line.
- **Messages stay on the stream they are on today.** A refused or failed run of `sform` still writes its message to standard output, as documented. The issue can be read as a wish to move it; section 3 of the plan says why it was not.
- **Wrapped lines are complete now, also on a console.** This is a second bug, found in the code review (section 1).

## What Was Done

The numbers are the ones of the plan. A section without a remark was built as planned.

### 1. `ExtendedConsole` decides how it renders

`src/Libraries/CLI/Toolkit/src/Output/ExtendedConsole.cs`. As planned.

**Beyond the plan:** Alba cuts the end of a wrapped row when the document has a margin, and every `Write` and `WriteLine` of the toolkit gave it one. At some widths one or two characters were lost at the end of each wrapped row: with 250 characters a word of 324 arrived with 322, and `COLUMNS=80 sform account settings` ended the path of its file with `.jso`. It was so on a console and in `SformConsole` too. The margin is a padding now, which looks the same and loses nothing at any width from 20 to 300.

`WritesToConsole` asks about the standard output of the process, not about a writer set with `Console.SetOut`. Only `sform run` sets one, and it renders nothing.

### 2. `sform` uses the console of the toolkit

As planned. `SformConsole.cs` is deleted.

### 3. Messages stay where they are

As planned: no code.

### 4. Tests

- `src/Libraries/CLI/Toolkit/test` is new, with 38 tests. Without the change of the rendering, 23 of the first 36 failed, among them all 6 that start the built example. The 2 tests of the wrapped rows fail without the padding.
- `QrCodeWriterTests` counted the lines of a caption with a copy of the toolkit's rendering. It uses the toolkit now.
- `ProgramProcessTests` of `sform`, the self test in the pseudo terminal and `ProgramTests` of `mrepo` (`mrepo list`): as planned.

### 5. CI on Windows

As planned. The workflow also starts for changes of `Toolkit.Example`, which its tests run.

### 6. Documentation

As planned, and two limits that the code review found are written down in the readme of the package: a question needs a console for the input **and** the output, and a table leaves out the columns that do not fit into the width. The second one is in `sform.md` too.

## Code Review

Four reviews (the toolkit, the tools that use it, the tests with CI, the documentation), each with a second one that tried to refute the findings:

| Finding | Result |
|---|---|
| Wrapped rows lose up to two characters | Fixed, see section 1 |
| The new readme told to ask questions when only the input is a console, and then they crash | Fixed |
| A comment said that two `Write` calls share a line on a console too | Corrected |
| A table leaves out the columns that do not fit, without a notice | Was so before; documented |
| With `Console.SetOut(Console.Error)` and only the output redirected, messages are not wrapped at the width of the terminal | Accepted and in the comment of `WritesToConsole`; no tool of the repository is affected |

A review by Grok on the pull request followed, with 11 findings. Each was checked against the code and with runs on a real console and with redirected output:

| Finding | Result |
|---|---|
| The comment of `WritesToConsole` promised plain text for every writer of `Console.SetOut` | Corrected: on a console the rows are still rendered for the console |
| `Write` continues the line in plain text and starts a new row on a console | Documented in the readme of the package; no command of `sform` or `mrepo` is affected |
| Progress bars crash in the same way | Not so: a bar draws nothing when the output is redirected. Only `WriteLine` of a bar needs a console, which the readme says now |
| A spelling mistake in the text of a test | Corrected there; the messages of `sform` have it too, see below |
| `WritesToConsole` as a default member of `IExtendedConsole` | Not taken: the only other implementation was `SformConsole`, and three tests want "no console" from any other one |
| A test of the padding for wide cells of a table | Not taken: tables never lost characters, so the test would pass with the mistake too |
| Two writers (`System.Console.Out` and `IConsole.Out`), `PlatformNotSupportedException`, the internal constructor for tests, the error output at the end of a captured run | Not taken: no effect on Windows, Linux or macOS, or done on purpose |
| The version of the next release | No change here, see below |

## Checks

On Windows 11, Debug, on 2 January 2027:

| Check | Result |
|---|---|
| `dotnet test --project src/Libraries/CLI/Toolkit/test` | 38 passed |
| `dotnet test --project src/Platform/Cli/test` | 3283 passed, 7 skipped (not for Windows) |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 155 passed |
| `dotnet test --project src/Monorepo/Cli/test` | 833 passed, 3 skipped (POSIX shells) |
| `dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"` | 53 passed |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"` | 227 passed |
| `mrepo list` and `sform account settings` from a console of their own with `> file` and with `> file 2>&1` | Plain lines, exit code 0 |

Not checked by hand: Linux and macOS. The tests run on Linux in CI.

## Left for later

- **`sform` checks only the input before a question.** With only the output redirected from a terminal, a command that asks ends with the error of Sharprompt instead of the hint. `mrepo` checks neither.
- `ThemedError` of the toolkit takes the color for unimportant text (`LowlightColor`), not `ErrorColor`.
- `WriteLine` and `WriteErrorLine` of a progress bar need a console. Without one on Windows, the message is lost or the bar fails when it ends. Nothing in the repository calls them.
- A table whose columns have a fixed size fails when they are wider than the output. It did before, and no tool has such a table.
- Seven commands of `sform` say "You account is not registered". Its tests and the test case SGN-OUT-05 expect this text, so it is a change of its own.
- The fix reaches the users of the packages `42.CLI.Toolkit` and `42.Monorepo.Cli` with their next release. For the toolkit, `mrepo release` counts from the tag 1.0.0 and will offer 1.0.1, which NuGet.org already has: pick `change version`, and at least 1.1.0, because the package also moves from .NET 8 to .NET 10.
