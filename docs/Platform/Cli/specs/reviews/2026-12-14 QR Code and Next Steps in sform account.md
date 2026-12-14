# QR Code and Next Steps in sform account

## Overview

`sform account` now draws a QR code of the device code sign-in page in a terminal, so a person can finish the sign-in on a phone instead of opening or copying the address. After a new sign-in, and after `sform account register` created an account, it names the next steps: on the hosted API the admin UI (`https://app.2s.42for.net`), the exhibition (`https://exhibition.2s.42for.net`) and the documentation (`https://42for.net/platform/documentation/`), and on any other API the documentation alone. A person without an account on the hosted API is also offered the admin UI's onboarding, with a QR code of the admin UI. The plan is [2026-12-14 QR Code and Next Steps in sform account](../2026-12-14%20QR%20Code%20and%20Next%20Steps%20in%20sform%20account.md) (Linear 424-414). It was delivered in three commits: the QR code in the prompt, the next steps and the onboarding, and the documentation. Two more commits hold the fixes of an independent review of the diff and of a second check of the first fix.

## What Was Done

### 1. The QR code as text

As planned, in `src/Platform/Cli/src/Output/QrCodeText.cs`. `Render(payload)` encodes with `QrCode.EncodeText(payload, QrCode.Ecc.Medium)` of Net.Codecrete.QrCodeGenerator 3.2.1 (MIT, no dependencies) and returns one line per two rows of modules, with the quiet zone of four modules (`QUIET_ZONE`). The upper half of a line is row `2k`, the lower half row `2k + 1`: `█`, `▀`, `▄` or a space. `GetModule` answers light outside the code, which draws the quiet zone. `DataTooLongException` reaches the caller.

The package is in `Directory.Packages.props` in alphabetical order and referenced by `Cli.csproj` without a version. QRCoder, which the CodeRabbit plan of the issue named, was not taken: its `net6.0` build depends on `System.Drawing.Common`.

The sizes of the plan's table hold: the 63 characters of the hosted AuthKit address give 41 × 21, the Entra ID address 37 × 19, and the admin UI 33 × 17. The tests decode each of them.

### 2. Drawing it in the terminal

In `IQrCodeWriter.cs`, `QrCodeWriter.cs` and, a file of its own unlike the plan's listing, `QrCodeTerminal.cs`. The deviation from the plan's signature is the caption: `TryWrite(Uri address, params object[] caption)` takes the elements of a line, as the toolkit's `WriteLine` does, so the user code in the caption is highlighted like the code in the text above it.

`TryWrite` checks, in this order, and writes nothing when one fails:

1. `SFORM_QR_CODE` is not `never`.
2. Standard output goes to a console (`SformConsole.WritesToConsole`, through `OutputTerminal`).
3. `NO_COLOR` is empty.
4. `TERM` is not `dumb` (`TerminalCapabilities.IsDumb`, new).
5. The payload fits a version (`DataTooLongException` is caught).

Then the size: the width must be known and at least the indent of two columns, the code and one free column; a known height must hold the caption, the code's lines and the line where `sform` waits. The plan counted the caption as one line. It counts its lines as the toolkit wraps them at the window's width now (see 10). Otherwise one lowlighted line says `The terminal is too small for a QR code; it needs <c> columns and <r> lines.` and `TryWrite` returns `false`. The hint names the least width and the height at that width, where the caption takes the most lines, so the size it names always draws the code. The hosted AuthKit address needs 44 columns and 25 lines there; at 80 columns its caption takes two lines, so a window of 80 × 24 shows it whole. The toolkit wraps at the console's buffer width, and the check reads the window's: they are the same in the terminals of today, and a buffer wider than the window only takes fewer lines.

The caption goes through the toolkit. The lines go to the inner console inside `UseUtf8Output()`. With escape codes, each line is the indent, `ESC[38;2;0;0;0m ESC[48;2;255;255;255m` (with 24-bit color) or `ESC[30;47m`, the line, and `ESC[0m` before the line end. Without them (a Windows console without virtual terminal processing), the console colors are set to black on white and reset for each line. The output is flushed at the end.

`QrCodeTerminal` holds functions, so building the writer reads no terminal: McMaster builds `AccountCommand` for every `sform account …` command. `Startup` registers `IQrCodeWriter` as a singleton.

### 3. `SFORM_QR_CODE`

As planned. `SformVariables.QR_CODE`, `QR_CODE_AUTO` and `QR_CODE_NEVER`, and `SformEnvironment.IsQrCodeOff` (`never` in any case, trimmed). `AccountCommand` has an `ExtendedHelpText` that names the variable, so `sform account --help` shows it. No option and no settings key was added, so the coverage checks of `Cli.AutomationTests` need no new case.

### 4. The hosted platform

As planned, in `src/Platform/Cli/src/Configuration/HostedPlatform.cs`. `IsHostedApi(baseUrl)` is true for an absolute `https` address whose host is `api.2s.42for.net` in any case; `http`, other hosts and look-alikes such as `api.2s.42for.net.example.com` are not the hosted API.

`exhibition.2s.42for.net` is used as the issue names it, but it does not resolve yet (checked on 2026-12-14: `app.2s.42for.net` and the documentation answer `200`, the exhibition host has no DNS record). The pull request and the issue say so: the host needs a custom domain or a redirect, for example to `https://42for.net/platform/live-demo`, before a release of `sform` names it.

### 5. Next steps, and the admin UI for a person without an account

In `src/Platform/Cli/src/Output/NextStepsConsoleExtensions.cs` (`WriteNextSteps`, `WriteOnboarding`). `AccountCommand` and `AccountRegisterCommand` take `IOptions<GeneralOptions>`.

| Run | Added |
| --- | --- |
| `sform account`, a new sign-in to an account, with or without a default project (exit `0` or `43`) | the next steps after the existing lines |
| `sform account`, an account that is not registered (a new sign-in or a stored session, exit `43`) | the sentence, unchanged but now with a line end, then on the hosted API the onboarding lines, the documentation line, and last the QR code of the admin UI; on any other API the documentation line |
| `sform account`, a stored session with an account | nothing |
| `sform account register`, the account is created | the next steps after the default project is saved |
| a registered user, a declined age, changed agreements, a machine, any failure | nothing |

The plan put the QR code of the admin UI before the documentation line. It comes last now (see 10), so that nothing but the shell's prompt follows a QR code, which its size check counts. The addresses are written as the issue names them, without the trailing slash `Uri.AbsoluteUri` adds. No line of the next steps names `account register`, which the automation tests' target check reads as an account that does not exist. The exit codes and the existing lines stay.

### 6. The QR code in the prompt

After the expiry line, the prompt draws the QR code of the complete address with the caption "Or scan this QR code with your phone to open the page with the code `<code>` filled in:", or, without a complete address (Entra ID), of the verification address with "Or scan this QR code with your phone to open the page, then enter the code `<code>` there:". The JSON line of `SFORM_DEVICE_CODE_OUTPUT=json` stays the first output, on standard error. The plan drew the code before `-b` opens the browser. It comes after it now (see 10), so the notice of a browser that cannot start stands above the code and the QR code ends the prompt.

### 7. Tests

In `src/Platform/Cli/test`:

- `Output/QrCodeTextTests` and `Output/QrCodeWriterTests`, with the test-only decoder `Output/QrCodeDecoder` on ZXing.Net 0.16.11 (Apache-2.0, referenced by the test project only): round trips of the three addresses and one with `&`, `+`, `%2B` and `%20`, the sizes, the quiet zone, the characters, `DataTooLongException`, the escape codes and the console colors, every case that draws nothing, the hint at the edges of the size checks (also with the real caption of the prompt, wrapped), the caption's line count against Alba's own rendering from 32 to 130 columns, the caption before the code, and that building the writer, also through the constructor `Startup` uses, reads nothing of the terminal or the console.
- `Commands/AccountCommandSignInTests`: the caption and address of both prompts, the QR code drawn after the text and after the browser opens (and after the notice of a browser that cannot start) and decoded to the complete address, no caption without a code, the JSON line before the code; the next steps after a new sign-in on the hosted API (exit `0` and `43`) and the documentation alone for a local API, a look-alike host and no address; nothing after a stored session; the unregistered account with the onboarding, the QR code of the admin UI (also drawn last, after the documentation, and decoded) and the documentation, or the documentation alone. `RecordingConsole` records, for each line, how much had gone to the inner console by then (`OutputAtLines`), so the tests see the order of the lines and the code.
- `Commands/AccountRegisterCommandTests`: the three exact line lists end with the documentation line; the hosted API's next steps; nothing for a registered user, a declined age and changed agreements.
- `Commands/AccountCommandTests` (machines) passes a strict `IQrCodeWriter` mock and the hosted API, and keeps its exact line lists: a machine writes neither a code nor next steps.
- `Configuration/HostedPlatformTests` and `Configuration/SformEnvironmentTests` (`IsQrCodeOff`).
- The construction sites of `AccountDefaultProjectWritersTests` and `RedirectedInputTests`.

Runs: `dotnet test --project src/Platform/Cli/test` passed (2 690 tests), and `Cli.AutomationTests` with `--treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"` passed (94 tests). The automation cases against a deployed API were not run: their streams are redirected, so they see no QR code, and the lines they read stay.

**Not verified:** scanning both QR codes with a phone, a run in a real terminal against the hosted API, and the look in a Windows console host, Windows Terminal and a Linux terminal. The tests decode the rendered lines with ZXing, which shows that the matrix and the quiet zone are right, not how a terminal font draws the half blocks.

### 8. Documentation

As planned:

- `docs/42for.net/cli/sform.md`: in Sign in, the QR code, its captions, its size and the hint, when it is not drawn, `SFORM_QR_CODE=never` and terminals that draw the block characters two cells wide; in A new account, the admin UI's onboarding on the hosted platform and the next steps; in Run without a terminal, no QR code with redirected output; in the table of variables, `SFORM_QR_CODE`, and `NO_COLOR` also turns off the QR codes.
- `docs/42for.net/install.md`, `platform/documentation/quick-start.md` and `cli.md`: `sform account` mentions the QR code (and, in `install.md`, the next steps).
- `docs/Platform/Storyteller/authentication.md`, the AuthKit sign-in: the QR code of the complete address.

### 9. Out of scope

As planned: no option or settings key, no admin UI setting for a self-hosted deployment, no DNS record for the exhibition, no default hosted `general.baseUrl`, the typo "You account" kept, and no change of the automation cases.

### 10. Fixes after the review

An independent review of the diff (three reviewers: the rendering and terminal logic, the command flow with the automation tests' contracts, the tests and docs; each finding checked by an adversarial verifier) confirmed two findings. Commit `fix(platform): count the wrapped caption in the size check of the sform QR code (424-414)`:

- **The caption's lines.** The height check counted the caption as one line. The toolkit wraps it at the window's width less its margins, and the caption of the AuthKit prompt takes two lines at 80 columns and three below 48. At 44 × 23, which the check accepted, the first two lines of the caption, with the user code, scrolled out of view above the code. `QrCodeWriter.CountCaptionLines` now counts the lines as Alba wraps them (words, and a word longer than a line broken), and the check and the hint use it. A test compares the count with Alba's rendering of the caption at every width from 32 to 130 columns. `docs/42for.net/cli/sform.md` gives the new sizes.
- **StyleCop SA1203.** The constants of `AccountCommandSignInTests` came after its static fields; they come first now.

Three findings were refuted, and all three were still taken up: `Building_WithTheConsoleOfStartup_ReadsNothingOfIt` builds the writer through its public constructor on a strict console; the order of the caption, the code, the browser and the onboarding lines is now asserted (`OutputAtLines`); and the sentence of `install.md`, which could be read as promising next steps to a first sign-in, now says what a first sign-in prints and what follows once the account exists.

A second check of that commit and of this review found two more problems, fixed in commit `fix(platform): end the output of sform account with its QR code (424-414)`:

- **The hint.** It named the least width with the height at the window's width, a pair that the check could still refuse (at 80 × 23, "44 columns and 24 lines", while 44 × 24 needs 25). It names the height at the least width now, the most lines the caption takes, so the size it names always draws the code.
- **Lines after a QR code.** The size check counts one line after the code, where `sform` waits. With `-b`, a browser that cannot start printed its notice after the code, and the onboarding printed the documentation line after the QR code of the admin UI, so the caption could scroll out of view. The browser now opens before the code is drawn, and the QR code of the admin UI comes after the documentation line: a QR code always ends the output.
