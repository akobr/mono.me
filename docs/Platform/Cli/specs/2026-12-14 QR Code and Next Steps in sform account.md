# QR Code and Next Steps in sform account

Linear: [424-414](https://linear.app/424fun/issue/424-414/add-qr-code-to-sform-login-command).

Line numbers refer to the tree this plan was written against (`4b77ac9c8`). No application code is changed by this document.

## Problem

`sform account` (aliases `sform access` and `sform login`) signs a person in with a device code. It prints an address and a code. The person opens the address in a browser: they click it, copy it, or pass `-b` so that `sform` opens it. A phone is often where the person is already signed in to their identity provider, but there the address has to be typed by hand.

The issue asks for:

1. a QR code in the console, which the person scans with a phone to finish the registration there, instead of clicking or copying the address;
2. links to the admin UI at `https://app.2s.42for.net`, the exhibition at `https://exhibition.2s.42for.net` and the documentation at `https://42for.net/platform/documentation/`, after the registration is finished.

The 2S Platform has two steps that a person may call "registration":

- the device sign-in, where a new person also signs up with the identity provider;
- the 2S account (organization, project, agreements), which `sform account register` creates in a terminal, or the admin UI's onboarding creates.

This spec covers both. The QR code of the device page finishes the sign-in on the phone. For a signed-in person without an account on the hosted platform, a second QR code opens the admin UI, whose onboarding creates the account on the phone. The links follow a new sign-in to an existing account and a new account.

The issue has a coding plan by CodeRabbit in its comments, read as a second opinion. This spec takes several of its ideas:

- encode the complete verification address when the provider gives one;
- keep the text prompt and the JSON contract;
- draw the code only where the terminal can show it;
- label the links as the hosted platform's.

It differs in three places:

- the links of the hosted platform are shown only when `sform` talks to the hosted API, because the CLI also serves deployments that people host themselves (see 4);
- the encoder is Net.Codecrete.QrCodeGenerator, not QRCoder, which would bring `System.Drawing.Common` into the tool (see 1);
- the admin UI gets a QR code of its own for a person without an account (see 5).

## Current State

### The device code prompt

- `AccountCommand` (`src/Platform/Cli/src/Commands/Account/AccountCommand.cs`) signs in with `IAuthenticationService.LoginWithDeviceCodeAsync(ShowSignInPromptAsync, SelectOrganizationAsync, organization)` when there is no stored session (line 92).
- `ShowSignInPromptAsync` (lines 273-305) does three things in order:
  1. With `SFORM_DEVICE_CODE_OUTPUT=json`, it first writes `DeviceCodePrompt.ToJsonLine()` to standard error and flushes it at once. This is the contract for programs. It is documented in `docs/42for.net/cli/sform.md` ("The device code for programs") and read by `Cli.AutomationTests` (`Access/DeviceCodeSignIn.cs`).
  2. It writes the header `Sign in`, then:
     - `To sign in, open <VerificationUri> and enter the code <UserCode>.`;
     - `Or open <VerificationUriComplete> with the code filled in.`, when the provider gives a complete address (AuthKit does, Entra ID does not: `EntraIdAuthenticationService.cs`, lines 66-70);
     - `The code expires in N minute(s).`
     Both addresses are printed as `AbsoluteUri`.
  3. With `-b`, it opens `VerificationUriComplete ?? VerificationUri` through `IBrowserLauncher`. When the browser cannot be started, it says so.
- Nothing is written while the code is polled (`AuthKitAuthenticationService.LoginWithDeviceCodeAsync`), so whatever the prompt draws stays on screen until the sign-in ends.
- The hosted AuthKit domain is `palatial-omen-84.authkit.app` (`src/Platform/Deployment/parameters/prod.bicepparam`, line 23). Its complete address `https://palatial-omen-84.authkit.app/device?user_code=XXXX-XXXX` has 63 characters.

### After the sign-in

- A new sign-in prints `! You have been logged in as <user>` (line 93). A stored session prints `! You are already logged in as <user>` (line 107).
- `GetAccountAsync` then reads the account:
  - On `404`, it writes `You account is not registered, to create a registration call sform account register command.` with `Console.Write`, without a line end, and exits with `43` (lines 127-134).
  - Otherwise it writes the header `<name> @ <email>`, `Account ID: #<id>` and `You have access to N access points.` Then it writes either `No default project is set, please call sform account set command.` and exits with `43`, or the default project and exits with `0` (lines 136-157).
- `AccountRegisterCommand` (`Commands/Account/AccountRegisterCommand.cs`) creates the account in a terminal. It ends with `Account <user> (<name>) has been created.` and `Default project set to <org>.<project> with default view.` (lines 139-148).
- Nothing points to the admin UI, the exhibition or the documentation.
- The admin UI (`src/Platform/ui.admin`) sends a signed-in person without an account to its onboarding, or to the invitations when some are pending (`app/router/guards/auth.ts`, line 41). The onboarding has a step that joins the exhibition (`app/components/onboarding/OnboardingExhibition.vue`, `docs/42for.net/platform/live-demo.md`).

### What the automation tests read

`Cli.AutomationTests` runs `sform account` with redirected streams, never in its pseudo terminal. The terminal runs are `account register`, `account set`, `account points create` and `account settings editor`. They read:

- the text prompt, with `To sign in, open (?<uri>\S+) and enter the code (?<code>\S+?)\.` (`Access/DeviceCodePrompt.cs`, line 62);
- the header `^#\s+<name>\s+@\s+<email>\s*$` and `Account ID:\s*#<id>` (`Tests/SignIn/SignInOutput.cs`, `Access/AccountOutput.cs`);
- the unregistered sentence, with `ShouldContain` (`Tests/SignIn/LogoutTests.cs`, lines 163, 289 and 313; also the case SGN-OUT-05 in `docs/Platform/Cli.AutomationTests/test-cases.md`);
- before the first test, the output of each pool user's sign-in. If it contains `account register`, the whole run fails with "has no account on the target" (`CliTargetCheck.cs`, line 117).

CI runs these tests against the hosted API (`SFORM_general__baseUrl` from `UITESTS_Target__BaseUrl`).

### The console

- `IExtendedConsole` (`src/Libraries/CLI/Toolkit/src/Output/IExtendedConsole.cs`) renders documents with Alba.CsConsoleFormat. Alba lays text out and wraps it, so it does not suit a grid of characters that must stay as they are.
- `SformConsole` (`src/Platform/Cli/src/Output/SformConsole.cs`) is the registered console. `WritesToConsole` (line 60) is true only when standard output itself goes to a console, not to a file or a pipe.
- `TypeTagOutput` writes 24-bit escape codes, or console colors, straight to the inner console (McMaster's `IConsole`). `OutputTerminal` (`Services/Projects/OutputTerminal.cs`) says whether a terminal takes escape codes. `TerminalCapabilities` reads `NO_COLOR`, `COLORTERM` and `WT_SESSION`.
- `PlainOutputExtensions.UseUtf8Output()` (line 85) switches a physical console to UTF-8 for a scope, then back.
- On Linux and macOS, .NET writes no color change for `Console.ForegroundColor` when `NO_COLOR` is set, or when the terminfo entry of `TERM` has no colors (`TERM=dumb`, an unknown `TERM`). On Windows, `NO_COLOR` does not matter to .NET.
- No package of the CLI makes a QR code. Spectre.Console, referenced through `Spectre.Console.Json`, has none.

### The address of the API

- The API is `general.baseUrl` of `app.config.json` (`GeneralOptions.BaseUrl`), or `SFORM_general__baseUrl`. `sform.settings.json` ignores the `general` section.
- The committed default is the local development setup: `http://localhost:7071/api` with the AuthKit staging client. The hosted platform is `https://api.2s.42for.net/api` (`docs/42for.net/platform/documentation/typescript-sdk.md`, `src/Platform/Deployment/README.md`).
- Today, someone who follows the quick start (`dotnet tool install`, then `sform account`) reaches the hosted API only with `SFORM_general__baseUrl` or an edited `app.config.json`. The CLI automation tests in CI do this.
- The CLI has no setting for the address of an admin UI.
- `app.2s.42for.net`, `42for.net/platform/documentation/` and `42for.net/platform/live-demo` answer `200`. `exhibition.2s.42for.net` does not resolve ("Could not resolve host"): the deployment's `domains.bicep` binds only `api.2s` and `app.2s`.

### Coverage of the automation tests

`Cli.AutomationTests` wants every command, alias, option and fixed value of `sform` in a `[Covers]` of a test that has a Testiny case (`CommandCoverageTests`, `coverage-values.json`). The settings keys of `sform account settings set` and `unset` are such fixed values. A new option or settings key would therefore extend a case, its catalogue row and its test against a deployed API, such as ACC-STG-02 for the keys. An environment variable is no coverage item.

## Proposed Changes

### 1. The QR code as text

New `src/Platform/Cli/src/Output/QrCodeText.cs`:

```csharp
// A QR code as lines of text: two rows of modules per line, drawn with the half blocks ▀ ▄ █ and a space, with the
// quiet zone of four light modules on every side that a scanner needs. A dark module is a drawn half; the caller
// paints the lines dark on light.
internal static class QrCodeText
{
    public const int QUIET_ZONE = 4;

    // QrCode.EncodeText(payload, QrCode.Ecc.Medium). Throws Net.Codecrete.QrCodeGenerator.DataTooLongException when the
    // payload fits no version.
    public static IReadOnlyList<string> Render(string payload);
}
```

- **Package.** Net.Codecrete.QrCodeGenerator 3.2.1 is MIT licensed, targets `net6.0` and `netstandard2.0`, and has no dependencies. Its `PackageVersion` goes into `Directory.Packages.props` in alphabetical order, and its `PackageReference` into `Cli.csproj` without a version. QRCoder 1.9.0, which the CodeRabbit plan names, depends on `System.Drawing.Common` 6.0.0 for `net6.0`. The tool would ship that Windows-only library and its `Microsoft.Win32.SystemEvents` unused, and NuGet's audit would check them. The CLI draws the matrix itself in any case.
- **Error correction.** `Medium` is the minimum. `EncodeText` picks the smallest version and raises the level while the version stays the same. The encoder also mixes modes, so the upper-case user code is an alphanumeric segment. Checked with the encoder and decoded with ZXing.Net:

  | Payload | Characters | Version | Columns × lines with the quiet zone |
  | --- | --- | --- | --- |
  | the hosted AuthKit complete address | 63 | 4 | 41 × 21 |
  | `https://microsoft.com/devicelogin` (Entra ID) | 33 | 3 | 37 × 19 |
  | `https://app.2s.42for.net/` | 25 | 2 | 33 × 17 |

- **Characters.** A line takes rows `2k` and `2k + 1`:
  - both dark: `█`;
  - the upper dark: `▀`;
  - the lower dark: `▄`;
  - neither: a space.

  The size with the quiet zone (`4 × version + 17 + 8`) is odd, so the last line has a light lower half. A module is one column wide and half a line high, which is about square in a terminal cell. `GetModule(x, y)` answers light outside the code, which draws the quiet zone.
- **Full width.** Every line keeps its full width, without trimming, because the colors of 2 paint the light modules too.

### 2. Drawing it in the terminal

New `src/Platform/Cli/src/Output/IQrCodeWriter.cs` and `QrCodeWriter.cs`:

```csharp
public interface IQrCodeWriter
{
    // Writes the caption, then draws the QR code of address.AbsoluteUri on the standard output, and returns true.
    // Otherwise returns false: it writes nothing where the code is turned off or the output is no terminal to scan
    // it from, and only a lowlighted hint where the terminal is too small.
    bool TryWrite(Uri address, string caption);
}

// The terminal as the QR code needs it, read only when the code is about to be drawn.
internal sealed record QrCodeTerminal(
    Func<bool> WritesToConsole,         // SformConsole.WritesToConsole
    Func<int?> Columns,                 // Console.WindowWidth when > 0; IOException is null
    Func<int?> Rows,                    // Console.WindowHeight when > 0; IOException is null
    Func<bool> TakesEscapeCodes,        // as OutputTerminal: not redirected, and on Windows Spectre's Ansi capability
    Func<string, string?> GetVariable)  // NO_COLOR, TERM, COLORTERM, WT_SESSION
{
    public static QrCodeTerminal Of(IExtendedConsole console);
}

public sealed class QrCodeWriter : IQrCodeWriter
{
    public QrCodeWriter(IExtendedConsole console, SformEnvironment environment);
    internal QrCodeWriter(IExtendedConsole console, SformEnvironment environment, QrCodeTerminal terminal);
}
```

`TryWrite` checks the following in order, and writes nothing when one fails:

1. `SFORM_QR_CODE` is not `never` (see 3).
2. The standard output goes to a console (`WritesToConsole`). The code never goes into a file, a pipe or a log.
3. `NO_COLOR` is empty. The code needs its colors: in the theme's own colors, a dark theme inverts it, and on Linux and macOS .NET drops the colors with `NO_COLOR` anyway.
4. `TERM` is not `dumb`. Such a terminal declares that it has no colors and no cursor control.
5. The payload fits a QR code. `DataTooLongException` is caught.

Two more checks follow, and when one of them fails, `TryWrite` writes one lowlighted line, `The terminal is too small for a QR code; it needs <c> columns and <r> lines.`, and returns `false`:

6. The width is known, and greater than the code plus the indent of two columns, so the last column stays free. In the Windows console host, a line that fills the last column moves the cursor down by itself. The line end that follows would then leave an empty row between the lines of the code.
7. When the height is known, it is at least the code's lines plus two: the caption and the line where `sform` waits. A code taller than the window scrolls its top out of view, and the person cannot scan it without enlarging the window. When the height is unknown, the code is drawn.

The caption goes through the toolkit (`WriteLine`). The code is written to the inner console, not through Alba, inside `UseUtf8Output()`, so that the half blocks reach a Windows console of another code page. Each line is the indent in the console's own colors, then the line dark on light, then a reset of the colors and the line end:

- **The terminal takes escape codes.** Use `ESC[38;2;0;0;0m ESC[48;2;255;255;255m` (black on white) when `TerminalCapabilities.SupportsTrueColor`, else `ESC[30;47m`, and `ESC[0m` after the line. Escape codes do not depend on terminfo or on how .NET reads `NO_COLOR`.
- **A Windows console without virtual terminal processing.** Set `ForegroundColor = Black` and `BackgroundColor = White`, then call `ResetColor()`. The console API sets them directly.

The reset comes before the line end, so a scroll does not fill the next line with the white background.

`Startup` registers `services.AddSingleton<IQrCodeWriter, QrCodeWriter>()`. `QrCodeTerminal` holds functions, so building the writer reads no width. This matters because McMaster builds `AccountCommand` as the parent model of every `sform account …` command.

### 3. `SFORM_QR_CODE`

- `SformVariables.QR_CODE = "SFORM_QR_CODE"`, with the values `QR_CODE_AUTO = "auto"` and `QR_CODE_NEVER = "never"`.
- `SformEnvironment.IsQrCodeOff` is true for `never`, in any case and trimmed. Any other value, or none, means `auto`.
- The variable has a single underscore, so the `SFORM_<section>__<key>` provider sees a top-level key `QR_CODE` that nothing reads, and no override notice follows. This is the same as `SFORM_ICONS`.
- `AccountCommand` gets an `ExtendedHelpText` that names the variable, so it shows in `sform account --help`. Help text is no coverage item.
- It is a variable, not an option or a settings key, for two reasons:
  - The coverage check would want a new option or key in a case run against a deployed API (see Current State).
  - The people who never want the code set it once in their profile. For example, a screen reader would read 17 to 21 lines of block characters.

  A key `output.qrCode` next to it, as `output.icons` sits next to `SFORM_ICONS`, can follow together with the case ACC-STG-02.

### 4. The hosted platform

New `src/Platform/Cli/src/Configuration/HostedPlatform.cs`:

```csharp
// The 2S Platform that 42for.net hosts: its API, admin UI, exhibition and documentation.
internal static class HostedPlatform
{
    public const string API_HOST = "api.2s.42for.net";
    public static readonly Uri AdminUi = new("https://app.2s.42for.net");
    public static readonly Uri Exhibition = new("https://exhibition.2s.42for.net");
    public static readonly Uri Documentation = new("https://42for.net/platform/documentation/");

    // An absolute https address whose host is API_HOST, in any case.
    public static bool IsHostedApi(string? baseUrl);
}
```

- The admin UI and the exhibition of the hosted platform are named only when `general.baseUrl` is the hosted API.
  - For a deployment hosted elsewhere, or a local API, `app.2s.42for.net` is another platform, where the person's account does not exist.
  - The CLI knows no address of that deployment's admin UI.
  - Anyone who uses the hosted platform has `general.baseUrl` set to its API, so this check never hides the links from them.
- The documentation describes the CLI, the SDKs and the platform wherever it runs, so it is named for every deployment.
- `exhibition.2s.42for.net` is used as the issue names it, and it is one constant. It does not resolve yet (see Current State). The review, the pull request and the issue say so: the host needs a deployment change (a custom domain or a redirect, for example to `https://42for.net/platform/live-demo`) before a release of `sform` that names it.

### 5. Next steps, and the admin UI for a person without an account

New `src/Platform/Cli/src/Output/NextStepsConsoleExtensions.cs`:

```csharp
internal static class NextStepsConsoleExtensions
{
    // After a new sign-in to an account, and after sform account register created one.
    public static void WriteNextSteps(this IExtendedConsole console, bool hostedApi);

    // After the sentence that the account is not registered.
    public static void WriteOnboarding(this IExtendedConsole console, bool hostedApi, IQrCodeWriter qrCode);
}
```

`WriteNextSteps` for the hosted API writes an empty line, then:

```
Next steps on the hosted 2S Platform:
  Admin UI:       https://app.2s.42for.net
  Exhibition:     https://exhibition.2s.42for.net (the live demo, read-only)
  Documentation:  https://42for.net/platform/documentation/
```

For any other API, it writes an empty line and `The documentation is at https://42for.net/platform/documentation/.` The addresses are highlighted, the description is lowlighted, as in the other hints of `sform`. The text never contains `account register`, which `CliTargetCheck` reads as "no account" (see Current State).

`WriteOnboarding` for the hosted API writes:

```
Or create it in the admin UI at https://app.2s.42for.net; its onboarding also offers the exhibition.
Then choose your default project with sform account set.
```

then `qrCode.TryWrite(HostedPlatform.AdminUi, "To open the admin UI on your phone, scan this QR code:")`, then the documentation line. For any other API, it writes only the documentation line.

Where they are written:

| Run | Before | Added |
| --- | --- | --- |
| `sform account`: new sign-in, the account exists, a default project is set | exit `0` | `WriteNextSteps` after the default project |
| `sform account`: new sign-in, the account exists, no default project | exit `43` | `WriteNextSteps` after "No default project is set…" |
| `sform account`: the account is not registered (new sign-in or stored session) | exit `43` | the sentence keeps its words, now with a line end, then `WriteOnboarding` |
| `sform account`: stored session ("already logged in") with an account | unchanged | nothing. `sform account` is also how people and scripts check their session, so links would repeat on every run |
| `sform account register`: the account is created | exit `0` | `WriteNextSteps` after the default project is saved |
| `sform account register`: already registered, not signed in, a declined age, or changed agreements | unchanged | nothing |
| a machine sign-in, or any failure | unchanged | nothing |

Exit codes, the order of the existing lines and their words stay as they are. `AccountCommand` and `AccountRegisterCommand` take `IOptions<GeneralOptions>` for the address of the API. `AccountCommand` also takes `IQrCodeWriter`.

### 6. The QR code in the prompt

`ShowSignInPromptAsync` keeps everything it writes, in the same order. After the expiry line, and before `-b` opens the browser, it adds `_qrCode.TryWrite(prompt.VerificationUriComplete ?? prompt.VerificationUri, caption)`:

- With a complete address, the caption is `Or scan this QR code with your phone to open the page with the code <UserCode> filled in:`.
- Without one (Entra ID), it is `Or scan this QR code with your phone to open the page, then enter the code <UserCode> there:`.

The caption names the user code, so the code stays on screen next to the QR code. RFC 8628 (3.3.1) asks the person to compare it with the page when the complete address is used.

`TryWrite` checks everything before it writes, so the caption appears only above a QR code. The JSON line of `SFORM_DEVICE_CODE_OUTPUT=json` stays the first output, on standard error, and the QR code goes to standard output after the text. `-b` opens the same address as before.

### 7. Tests

The tests in `src/Platform/Cli/test` use xUnit v3, Shouldly, Moq and `RecordingConsole`.

- **`Output/QrCodeTextTests`.** A test-only decoder reads the rendered lines back: ZXing.Net 0.16.11 (Apache-2.0, no dependencies, `lib/net9.0`), with its `PackageVersion` in `Directory.Packages.props`, referenced by `Cli.UnitTests.csproj` only. Each half block becomes two modules, and each module a 4×4 block of gray pixels (`RGBLuminanceSource`, `Gray8`). `QRCodeReader` decodes them with the `PURE_BARCODE` hint, and the result must not be null. Cases:
  - Each payload of the table in 1, and an address with `&`, `+`, `%2B` and `%20`, decodes to itself.
  - Every line has the same width, the size of the table.
  - The first two lines, the last two lines, and the first and last four columns are light (the quiet zone).
  - A byte-mode payload of 3 000 characters (`https://example.com/?q=` and lower-case letters) throws `DataTooLongException`.
- **`Output/QrCodeWriterTests`.** These run on an inner console mock with a fake `QrCodeTerminal`.
  - In a console of 120 × 40, the code is drawn:
    - the caption comes first, then the lines;
    - every line starts with two spaces, then the escape codes `ESC[30;47m` or the 24-bit ones with `COLORTERM=truecolor`, then `ESC[0m`;
    - the decoded text is `AbsoluteUri` of an address with `%2B`.
  - Without escape codes, the console colors are set to black on white and reset for each line.
  - Nothing is written:
    - when the output is not a console;
    - with `SFORM_QR_CODE=never` (also `NEVER` and ` never `);
    - with `NO_COLOR`;
    - with `TERM=dumb`;
    - for a payload that fits no version.
  - The too-small hint, and no code:
    - when the width is unknown;
    - when the width is exactly the code plus the indent;
    - when the window is 80 × 20 for a code of 21 lines.
  - The code is drawn when the width is the code plus the indent plus one, at 80 × 24, and when the height is unknown.
  - `SFORM_QR_CODE=auto`, or another value, draws.
- **`Commands/AccountCommandSignInTests`** (the user sign-in):
  - the code of the complete address with its caption and user code;
  - the code of the verification address with the other caption, without a complete address;
  - no caption without a code;
  - the text lines unchanged;
  - the JSON line still first on standard error, and before the code;
  - `-b` unchanged.
  - Next steps after a new sign-in, for the hosted API (exit `0`, and exit `43` without a default project) and only the documentation for `http://localhost:7071/api` and `https://api.2s.42for.net.example.com`. They never contain `account register`.
  - Nothing after a stored session.
  - For the unregistered account:
    - exit `43`, and the sentence is unchanged;
    - for the hosted API, the onboarding lines, the QR code of the admin UI and the documentation;
    - for any other API, only the documentation.
- **`Commands/AccountCommandTests`** (the machine sign-in) gets `Mock.Of<IQrCodeWriter>(MockBehavior.Strict)` and keeps its exact line lists. This proves that a machine writes neither a code nor next steps.
- **`Commands/AccountRegisterCommandTests`:**
  - Its three exact line lists that end with "Default project set to …" (lines 88, 138 and 180) gain the next-steps lines.
  - New cases cover the hosted API and any other API.
  - Nothing is added for a registered user, a declined age, or changed agreements.
- **Construction sites** that get the new arguments:
  - `AccountCommandTests.cs:477` and `AccountCommandSignInTests.cs:343`;
  - `AccountRegisterCommandTests.cs:319`;
  - `AccountDefaultProjectWritersTests.cs:120,141`;
  - `RedirectedInputTests.cs:115,129`.
- **`Configuration/HostedPlatformTests`.** `IsHostedApi` is true for `https://api.2s.42for.net/api` and `HTTPS://API.2S.42FOR.NET/api/`. It is false for `http://api.2s.42for.net/api`, `https://app.2s.42for.net`, `https://api.2s.42for.net.example.com/api`, `null`, an empty string and a relative address.
- **`Configuration/SformEnvironmentTests`** (or the existing tests of the environment): `IsQrCodeOff`.
- **`StartupTests` / `CommandConstructionTests`:** the container builds both commands with the new parameters. The existing tests do this for every command.

To run them:

- `dotnet test --project src/Platform/Cli/test`;
- the target-free checks of `Cli.AutomationTests`, with `--treenode-filter "/**[Category=Coverage]"`, and its self tests.

The automation cases keep their expectations, which still hold: their streams are redirected, so they never see a QR code, and they read the lines that stay. Extending SGN-DEV-01 and SGN-OUT-04 with the next steps against the hosted API is a follow-up together with their Testiny cases.

These are manual checks:

- a run in a terminal with `SFORM_general__baseUrl=https://api.2s.42for.net/api`;
- scanning both codes with a phone;
- a Windows console and a Linux terminal.

The review records whatever could not be checked as not verified.

### 8. Documentation

- `docs/42for.net/cli/sform.md`:
  - **Sign in:**
    - the QR code, what it opens, and when it is drawn or not (no terminal, too small, `NO_COLOR`, `TERM=dumb`);
    - `SFORM_QR_CODE=never`;
    - terminals that draw the block characters two cells wide (an "ambiguous width" setting, CJK fonts).
  - **A new account:**
    - the admin UI's onboarding on the hosted platform, with its QR code, then `sform account set`;
    - the next steps after the sign-in and after `account register`.
  - **Run without a terminal:** no QR code without a console.
  - The table of variables: `SFORM_QR_CODE`.
- `docs/42for.net/platform/documentation/quick-start.md`, `cli.md` and `docs/42for.net/install.md`: the comment of `sform account` mentions the QR code.
- `docs/Platform/Storyteller/authentication.md`, the AuthKit device flow (line 366): what `sform` shows, now with the QR code of the complete address.
- This spec, and a review in `docs/Platform/Cli/specs/reviews/` after the implementation.

### 9. Out of scope

- An option (`--no-qr`) or a settings key (`output.qrCode`). See 3.
- A setting for the admin UI of a self-hosted deployment. Another way would be for the API to advertise its admin UI in `v1/auth/configuration`.
- The host `exhibition.2s.42for.net` (a deployment change), and shipping `https://api.2s.42for.net/api` as the default `general.baseUrl` of a released `sform`. Until then, only someone who sets the address sees the hosted links.
- The typo "You account" in the unregistered sentence. Three automation assertions, the catalogue row of SGN-OUT-05 and its Testiny case quote it. Fixing it is a change of its own that edits them together.
- New or changed automation cases. See 7.
