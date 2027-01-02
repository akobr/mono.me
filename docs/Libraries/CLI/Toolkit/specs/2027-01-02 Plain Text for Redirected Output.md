# Plain text for redirected output

Issue [424-211](https://linear.app/424fun/issue/424-211). `Toolkit/` stands for `src/Libraries/CLI/Toolkit/`.

## Problem

The console of the CLI toolkit renders every line, header, important line and table with Alba.CsConsoleFormat. Alba expects a console. When the output goes to a file or a pipe, two things go wrong:

| How the tool is started on Windows | Result today |
|---|---|
| Standard output **and** error redirected: `mrepo list *> list.txt`, a CI step, a program that captures both | `IOException: The handle is invalid`. The tool reports `Total mayhem, the tool is broken!` and ends with `1` |
| Only standard output redirected from a terminal: `sform account settings > settings.txt`, `… \| findstr x` | No crash, but all rows of a table are **one line**, and each row is filled with spaces up to the width of the terminal |

Both were reproduced on 2 January 2027 with the code of `main`: the first one with `mrepo list` and with `Toolkit.Example`, the second one with `sform account settings` (a table of 7 rows became one line of 800 characters) and with `Toolkit.Example`.

On Linux and macOS nothing crashes, but without `TERM` the width is 0 and the text is lost. The joined rows are there too.

`sform` no longer crashes: since 424-215 it has a console of its own, `SformConsole`. So the crash of the issue is fixed in `sform` already, but not in `mrepo` and not for other users of the toolkit. The second failure is open everywhere, also in `sform`.

## Current State

**The toolkit**, `Toolkit/src/Output/ExtendedConsole.cs`:

- `Write(Document)` (line 135) and `WriteExactDocument` (line 142) call `ConsoleRenderer.RenderDocument(document)`. Everything rendered goes through these two: `WriteLine`, `WriteTable`, and `WriteHeader` and `WriteImportant` of `RendererExtensions.cs`. Trees are written directly to `IConsole` and are not affected.
- `RenderDocument` takes its width from `Console.BufferWidth`. On Windows this needs standard output or standard error to be a console. Standard input does not help, although comments in `sform` say so.
- Alba's `ConsoleRenderTarget` ends a row only when the document is narrower than the console. At the full width it relies on the console to wrap, and a file does not wrap.
- There is no test project for the toolkit.

**`sform`**, `src/Platform/Cli/src/Output/SformConsole.cs`:

- It wraps `ExtendedConsole`. When `Console.BufferWidth` throws or is 0, it renders a document as plain text: `COLUMNS` characters wide (at least 20, 250 when it is not set), each row on its own line, without trailing spaces. With a width it hands every call to the toolkit, also when standard output is redirected.
- `WritesToConsole` (line 60) says if standard output goes to a console. `OutputTerminal.cs:17` and `ProjectSettingsConsoleExtensions.cs:99` and `:108` ask it before they show colors, icons and the names of the project.
- Its comment says: "The fix belongs in the toolkit's ExtendedConsole; this class can go once it is there."

**Where messages go.** `sform.md` ("Output for scripts") documents that a refused or failed run writes its message to **standard output**, and the exceptions write to standard error with `WriteErrorLine`. About 200 assertions of the automation tests check the first part. `WriteImportant` also writes about 47 results of successful runs.

**CI.** `ProgramProcessTests` of `sform` starts the built tool with all streams redirected, but runs only on `ubuntu-latest`, where nothing crashes. No workflow runs captured output through the toolkit on Windows.

## Proposed Changes

### 1. `ExtendedConsole` decides how it renders

- **New `public bool WritesToConsole`**: true when standard output is not redirected (`IConsole.IsOutputRedirected`) and there is a console width above 0. The width is read once, when it is first needed, and an `IOException` counts as no console.
- **With a console** nothing changes: Alba renders at the width of the console, with colors.
- **Otherwise a document becomes plain text**, with the code of `SformConsole`: `COLUMNS` or 250 characters wide, at least 20, each row on its own line, no trailing spaces, no colors. The last row is not ended, as on a console, because `WriteLine` and `WriteTable` write the line end after it.
- The text goes to `IConsole.Out`, which is read at each call. A tool that sends its output elsewhere with `Console.SetOut`, such as `sform run`, keeps that.
- Both render methods go through one private method, so no command changes, and `WriteTable` has no copy.
- The public constructor stays. An internal one takes the width and the variables, for tests: `ExtendedConsole(IConsole console, Func<int?> consoleWidth, Func<string, string?> getVariable)`. `InternalsVisibleTo` names the unit tests of the toolkit and of `sform`.

`IExtendedConsole` gets no new member. It has other implementations, also in tests, and only `sform` asks the question.

**Why 250 and not the width of the terminal:** a file is read by programs and in editors. A row of a table that is cut into two lines at 80 characters is hard to search with `grep`. `sform` already works so without a console, and then the result does not depend on the window it was started from.

### 2. `sform` uses the console of the toolkit

- `SformConsole` is deleted, and `Startup.cs` registers `ExtendedConsole`.
- `OutputTerminal` and `ProjectSettingsConsoleExtensions` ask `ExtendedConsole { WritesToConsole: true }`. Another implementation answers no, as today.
- `SformVariables.COLUMNS` goes, because only the toolkit reads the variable now.
- Visible change: `sform … > file` from a terminal writes one line per row, without padding.

### 3. Messages stay where they are

The issue asks to "keep error messages on standard error". What is on standard error today stays there: the plain text takes the same way as the rendered text. `WriteImportant` is **not** moved to standard error. It would break the documented contract above and the scripts that follow it, and it would move results there too.

### 4. Tests

- **New project `Toolkit/test/Toolkit.UnitTests.csproj`** (`42.CLI.Toolkit.UnitTests`, xUnit v3, in `42.mono.slnx`):
  - `ExtendedConsoleTests`: the tests of `SformConsole` move here. New ones: a redirected output with a console width is plain text, every row of a table is a line, and `WritesToConsole` for each combination.
  - `RedirectedOutputTests` starts the real `Toolkit.Example` and captures its output: all streams redirected on every system. On Windows also in a hidden console of its own, with only standard output redirected and with standard output and error redirected. These are the two failures above.
- **`sform`**: `ProgramProcessTests` gets `account settings`, the first table there. The self test `ProjectSettings_InATerminal_…` of `Cli.AutomationTests`, which redirects the output inside a pseudo terminal, checks that each row is a line of its own. It runs on Linux in CI.
- **`mrepo`**: `ProgramTests` gets a command with rendered output.

### 5. CI on Windows

`.github/workflows/Platform.Cli.UnitTests.yml`, which already starts for changes of the toolkit:

- The job `checks` also runs the tests of the toolkit. Nothing else runs them.
- New job `windows` on `windows-latest`: the tests of the toolkit, and `ProgramProcessTests` of `sform`, which run real `sform` commands with captured output. `Platform.Cli-release.yml` calls this workflow, so a release waits for it too.

### 6. Documentation

- `docs/42for.net/cli/sform.md`: plain text for every redirected output, and the row of `COLUMNS`.
- `docs/Monorepo/mrepo-cli.md`: most commands no longer need a terminal. The crash moves to "The published version".
- `docs/Libraries/CLI/Toolkit/package-readme.md`: what happens with redirected output.
- `docs/github/workflows.md`, `docs/github/naming-convention.md` and `CLAUDE.md`: the tests and the Windows job.
- Comments that say that Alba needs a console: `BaseTriggerCommand`, `ConfigGetCommand` and its test.

## Not part of this plan

- **Questions** (`Confirm`, `Select`, `Input`) still need a terminal. `sform` stops with a message before it asks; `mrepo` does not.
- **The encoding** of redirected output on Windows, the OEM code page, stays as it is.
- **JSON with colors** of `sform` (`WriteJson`) keeps its escape codes in a file. It is written by Spectre and is not rendered by the toolkit.
- **A release of the NuGet package** `42.CLI.Toolkit`.
