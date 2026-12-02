# Phase 0 Spike of the Recording Mode

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 0 is the spike of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md). It answers the technical unknowns before the framework is built:

- the Screencast API of Playwright 1.63 together with tracing;
- whether the .NET trace records `Expect` calls, and with what;
- the time base between the trace and the video;
- what `ShowActions` shows;
- the Testiny API for attachments on a test case.

No product code changed. The spike was a throw-away console program on the pinned `Microsoft.Playwright` 1.63.0 in headless Chromium (`.spike/RecordingSpike`, not committed). It drives a local page served through `context.RouteAsync`:

- a form with a text field, a password field, a button and a status;
- a second page with a grid.

The program records four steps with eleven actions and checks, one of which fails on purpose. A second mode of the program builds `recording.vtt`, `chapters.vtt` and `recording.srt` from the trace, and writes a player page with `<video>` and `<track>`. Headless Chromium then grabs frames of the video with the captions rendered.

The Testiny part was a set of PowerShell scripts against the real API, with the key from the user secrets of `UI.Admin.AutomationTests`. They uploaded to case TC-2 (ANN-BLK-01) of project `2SP`.

Most of the plan holds. Two findings change it:

- **Case attachments cannot be deleted through the API**, so the "replace, never add" of section 4 does not work as planned. This needs a decision (see "Decisions needed").
- **`OnFrame`'s `Timestamp` is useless in .NET**, so the time base comes from the trace instead.

## What Was Done

### 1. Steps and verifications in the .NET trace (spec sections 1 and 2)

**`Expect` calls are in the trace.** Each one is a `before`/`after` pair of `Frame.expect`.

- The `title` is the .NET method, e.g. `Expect "ToHaveTextAsync"`.
- `params` carries:
  - `selector`: the internal selector, e.g. `internal:role=button[name="Create 1 annotation"i]` or `internal:label="Keys"i`;
  - `expression`: e.g. `to.be.visible`, `to.be.hidden`, `to.be.enabled`, `to.have.text`, `to.have.value`;
  - `expectedText`: e.g. `[{"string":"Created 1 annotation.","ignoreCase":false,"normalizeWhiteSpace":true}]`;
  - `isNot`, and `timeout`.
- `ToContainTextAsync` is `to.have.text` with `"matchSubstring":true`.
- `Not.ToHaveValueAsync("")` has `"isNot":true`.
- A failed check has `error` on its `after` event (`{"message":"Expect failed","stack":…}`). A passed one has none.

**`Locator.Describe("Bulk create result")` works.** It appends `>> internal:describe="Bulk create result"` to the selector, so the renderer can prefer the description.

**Steps work as tracing groups.**

- `Tracing.GroupAsync(title)` writes a `before` event of class `Tracing`, method `tracingGroup`, with the step title as `title`.
- Every call inside the group has `parentId` set to the group's `callId`.
- `GroupEndAsync` writes the group's `after` with `endTime`.

So the timeline builder can attach events to steps by `parentId`, with no time arithmetic.

**The trace also holds calls that are not the test's:**

- `Route.fulfill` with the whole response body;
- `waitForTimeout`;
- the screencast calls (`Page.screencastStart`, `screencastShowActions`, `screencastChapter`, `screencastStop`).

The builder keeps `Frame.*` actions and `Frame.expect` only.

**A `fill` keeps its value in clear in the trace**: `"value":"S3cret-Pa55word"`, a dummy secret of the spike. The builder must pass every value through `Redact` and mask the values of password fields, as section 2 planned.

A first renderer of these events made readable captions. Examples:

- `✔ field "Keys" is visible`
- `✔ button "Create 1 annotation" is enabled`
- `✔ Bulk create result has the text "Created 1 annotation."`
- `✔ field "Keys" not: has the value ""`
- `✘ text "This text is not there" is visible`
- `✔ grid "Annotations" contains "rst.spike"`

### 2. The time base (spec section 2.1)

- **`OnFrame`'s `Timestamp` cannot be used in .NET.** In 1.63 it is a `float` (single precision) of milliseconds since the epoch. Near 1.8 × 10¹² a float has a step of 131,072 ms. All 332 frames of a run had the same value, 45 s away from the real time. The callback also gets every frame as a JPEG, which costs for nothing. The framework does not use `OnFrame`.
- **The trace gives the time base itself.** Video time 0 is the `endTime` of the `Page.screencastStart` call in the trace. Every event's video time is then `startTime − t0`.
  - Check: from `screencastStart` to `screencastStop`, the trace measured 18.33 s; the video lasts 18.28 s. The error is about 50 ms over the whole video.
  - In the grabbed frames, each caption appeared on the frame where its check happened.
  - For this to work, tracing must start **before** the screencast, so that `screencastStart` is in the trace.
- **For other uses,** the trace's `context-options` event has `wallTime` and `monotonicTime`, which map trace time to wall time (e.g. `1796246425546` and `978.702`).

### 3. The Screencast API with tracing (spec section 3)

**Headless Chromium at 1.63 records.**

- `Page.Screencast.StartAsync(Path, Size 1280×800, Quality 80)` wrote a VP8 WebM at 1280×800 and 25 fps.
- `StopAsync` finished the file in about 200 ms.

**`ShowActionsAsync(Cursor = Pointer, Position = Bottom, Duration = 800)` draws three things:**

- a pointer cursor;
- a red dot at the action point;
- an action label at the bottom, written as C# code, e.g. `Click GetByRole(AriaRole.Button, new() { Name = "Create 1 annotation" })`.

**`Expect` calls get no label.** Only actions do, as the plan inferred. The captions of the checks come from the timeline.

**`ShowChapterAsync(title, Description, Duration 2000)`:**

- shows a centred card with the title and the description over a blurred page;
- **blocks for its duration**: the call returned after about 2,320 ms, which is the 2,000 ms plus the 300 ms of `SlowMo`.

So the chapter card is itself the pause of section 3's `ChapterPauseMs`. No extra wait is needed.

**Tracing and the screencast interfere** when tracing takes screenshots:

| Order | Video | Trace |
|---|---|---|
| Tracing (`Screenshots = false`), then the screencast | Correct, 1280×800 | `screencastStart` is in it, so the time base is exact |
| Tracing (`Screenshots = true`), then the screencast | **Broken**: tracing's own screencast wins, and the page fills only 800×500 of a grey 1280×800 picture | Has screenshots |
| The screencast, then tracing (`Screenshots = true`) | Correct, 1280×800 | Has screenshots, but no `screencastStart`, so the time base needs the wall clock |

The plan's order (tracing without screenshots first, then the screencast) is confirmed as the right one.

**Size:** the spike's 18.3 s video took 0.80 MB (350 kb/s) at 1280×800 and quality 80. That is less than the 730 kb/s measured with `RecordVideoDir` at 1440×900, with a simpler page. The estimate of section 9 stands.

### 4. Secrets in the video (spec section 3, risks)

**`ShowActions` prints a fill's value in the video:** `Fill "S3cret-Pa55word" GetByLabel("Password")` was readable in the frame. The password field itself shows only dots.

**`HideActionsAsync()` before such a fill, and `ShowActionsAsync(…)` after it, removes the label.** The frame of the fill showed no label, and the field showed its dots.

The framework needs this for any typed secret:

- `ShowActions` is off for the whole of a test that signs in itself (`SignedIn => false`);
- a scope helper hides the labels around a fill of a value given to `AddSecret`.

### 5. Captions, chapters and SRT in a browser (spec sections 3 and 7)

**Chromium renders `recording.vtt` over the video** (`<track kind="captions" default>`).

- Cues with `line:0` sit on top, and cues with `line:-2` stack from the bottom.
- Overlapping checks were stacked as planned.

**`chapters.vtt` loads, but the native player shows no chapter menu.** The chapters track's mode is `disabled`. The player page of section 7 must build its own chapter list from the track's cues, as planned.

**Two refinements for the renderer:**

- **The checks of a step end with the step.** The last check of a step usually runs right before the next `Step`, and its 1.2 s caption then shows under the next step's card. Recording mode should hold about 600–800 ms after the last call of a step before it shows the next card. One option is a pause at the start of `Step` when a step is already open.
- **The SRT merge produced cues of 19 ms** where a step's end and a check's start nearly met. The merge must snap boundaries that are closer than about 100 ms together.

### 6. Testiny attachments on a test case (spec section 4)

What was called, and what happened:

| Call | Result |
|---|---|
| `POST testcase/upload-attachment/2?title=…&filename=…&mime_type=…` | HTTP 200, the blob: `id`, `blob_id`, `size`, `category: "api-tc"` |
| `GET blob/{id}`, `POST blob/find` with `ids` | Found |
| `POST blob/find` with `filter: { project_id, filename }` (exact) or `title` with `op: like` | Found: a publisher can find a case's earlier set by a unique file name |
| `POST blob/find` with `map: { entities: ["testcase"], ids: { testcase_id } }` | Nothing. The uploaded blobs have no `blob_testcase_values` mapping, so a case's attachments cannot be listed by the case |
| **`DELETE blob/{id}`** | **HTTP 400 `API_INVALID_INPUT_DATA`: "Data rule violation 'blob_no_modify'"** |
| `POST blob/mapping/bulk/testcase?op=delete` | HTTP 500 `API_INTERNAL_ERROR` |
| `GET blob/raw/{id}/{blob_id}` with the key | HTTP 200 `video/webm`, `Content-Disposition: inline`, `Cache-Control: private`; no `Content-Length`, no `Accept-Ranges` (a `Range` request gets the whole file) |
| The same without the key, or with any `Origin` header (also `https://app.testiny.io`) | HTTP 403. The preflight answers without `Access-Control-Allow-Origin` |
| Storage usage or quota | No endpoint in the OpenAPI (`https://app.testiny.io/api/v1/swagger.json`) |

What this means:

- **Upload works.** The C# publisher can use `POST testcase/upload-attachment/{case}` as planned.
- **"Replace, never add" does not work with the API key.** The key cannot delete a case attachment or remove it from the case. Each re-recording would add a set, and the old sets would stay on the case.
- **The player page cannot load from Testiny.** Downloads need the key or a signed-in session, and cross-origin requests are refused. The download-and-open design of section 7 is the only one.
- **Seeking in Testiny's own tab may be limited**, because Testiny does not answer range requests.
- **The quota after a delete could not be checked.** Nothing could be deleted, and the API reports no usage.

**A slip of the spike that needs a hand clean-up.**

- The spike's PowerShell sent the two files as text, not raw bytes: an `if` expression enumerated the `byte[]`. So Testiny stored 3,145 B for the 928 B `recording.vtt` and 2,832,221 B for the 800,849 B `recording.webm`.
- These two blobs, **ids 35 and 36**, are attached to TC-2 with the titles "Spike 424-375 recording.vtt (to be deleted)" and "Spike 424-375 recording.webm (to be deleted)". The API could not delete them.
- They must be deleted in the Testiny UI. Deleting them there also shows whether the UI can delete what the API cannot.
- The C# client does not have this problem: it sends `ByteArrayContent`.

**Testiny holds the steps the narration needs.** The Testiny MCP's `listTestCases` returns, for TC-2:

- its 7 steps, indexed from 0;
- each step's action and `expectedResult`, e.g. step 3: "Click "Create 1 annotation"" → "The result "Created 1 annotation." replaces the form; no toast".

`Step(n, …)` maps to index `n − 1`.

### 7. Consequences for the next phases

- **Phase 1 (framework).**
  - Time base from the trace's `screencastStart`; no `OnFrame`.
  - Tracing with `Screenshots = false`, started before the screencast.
  - `ShowChapterAsync`'s `Duration` is the chapter pause.
  - A hold of about 700 ms before the next step's card.
  - `HideActions` around secrets, and `ShowActions` off for tests that sign in themselves.
  - Redaction of trace values.
  - Captions from `Frame.expect` events grouped by `parentId`.
  - `Locator.Describe` preferred in the renderer.
  - The SRT merge snaps boundaries.
- **Phase 3 (publishing).** It depends on the decision below. Finding the previous set by file name works, e.g. `ANN-BLK-01.recording.webm` and the same prefix for the other four files.
- **Phase 4 (player page).** Downloaded files only. The player builds its own chapter list from `chapters.vtt`.

## Decisions needed

**How a re-recording replaces the previous set on a Testiny case**, given that the API key cannot delete case attachments:

1. Ask Testiny whether an API key, or a key with more rights, can delete or detach a test case's attachments, and whether a deleted attachment frees quota.
2. Until then, either:
   - accept that sets accumulate on a case. The newest is recognisable by the date in its title, and each re-recording adds about 2 MB, so 1,000 re-recordings are about 2 GB;
   - or have a person remove old sets in the UI;
   - or reconsider where the reference recording lives.

The hand clean-up of blobs 35 and 36 in the Testiny UI answers part of question 1: whether the UI can delete them, and whether the attachment list of TC-2 showed them at all.
