# Phase 6 of the Recording Mode: the QA Review

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 6 is the last row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md): the agent step of section 8.3, "The QA review". Its own spec, [AI QA Review of Recordings](../2026-12-04%20AI%20QA%20Review%20of%20Recordings.md), records the decisions taken before it:

- the review runs through the Claude API in the recording run, so it is part of each published set;
- it is published to Testiny and shown in a Review tab of the player;
- the model is Claude Sonnet 5.5 (`claude-sonnet-5-5`), a setting.

Each recording of a test that passed now gets `review.json`. For every step of its case it says whether the recording's verifications back what the step promises: the checks that need no model, and Claude's verdict with the evidence and the gaps.

The branch `feat/424-375-qa-review` starts from phase 5 (PR #241). Before the first commit of the phase, the last two commits of phase 4 (PR #240: the case link without its folder, and the player's local Testiny helper) were merged into the stack and pushed to #241 too, so the player's code of all three phases is one.

| Commit | Content |
|---|---|
| `916a1c21` | The merge of `feat/424-375-player` into the stack (one conflict, both additions kept in `player.css`); also pushed to `feat/424-375-cli` |
| `3e00be66` | The spec |
| `31778f5c` | The libraries: the reviewer contract (Abstractions), the checks, the review file, the scope and session (Runtime), `UI.Automation.Review.Anthropic`, the publisher's new file; tests |
| `23655942` | The two automation projects, their recording profiles, `Record-Tests.ps1`, the two workflows |
| `af3ab3e2` | The player's Review tab and its tests; the probe of the Testiny helper only where the page may connect; the script's review cell |
| (this commit) | Docs and this review |

| Run | Result |
|---|---|
| `UI.Automation.Runtime/test` | 369 passed (15 new: the checks, the verdicts, the summary, the factory, the scope with and without a reviewer, a failing reviewer, publishing, a terminal) |
| `UI.Automation.Review.Anthropic/test` | 15 passed (new) |
| `UI.Automation.Reporting.Testiny/test` | 127 passed |
| `node --test test/` in `docs/42for.net` | 23 passed (4 new) |
| `Record-Tests.ps1 -Preview -Selection Cases -Cases 181,112` (no Claude key on this machine) | Both passed; each got `review.json` and a line in `reviews.jsonl` with the checks only and the reason; the table's Review column says so |
| The prompt on the real recording of TC-112, through Claude Code headless with Claude Sonnet 5.5, the same system prompt and schema | Steps 1–3 covered, steps 4 and 5 partial: "Nothing checks that the URL has q=type:exe has:config." and "Nothing checks that the URL no longer has q." Both are true gaps of the test. About 4,300 tokens in, 970 out, 7 s |
| The player in Chromium (Playwright), the sample set with that review, desktop light and dark, phone | The tab shows the verdicts, evidence and gaps; a step seeks the video; no console error |

## What Was Done

### 1. The review of a recorded test: `review.json`

As specified, schema `42.ui-automation.review.v1`, written by the scope as an artifact of the new kind `ArtifactKind.Review`. The records are in `src/Libraries/Testing/UI.Automation.Runtime/src/Recording/Review/`: `RecordingReviewFile`, `ReviewedTest`, `ReviewerRecord` (name, model and the tokens of the test's calls), `CaseReview`, `ReviewCounts`, `CaseStepReview`, `ExtraStep`, and the verdict names `StepVerdicts` and `CaseVerdicts`. They are serialized by the timeline's source-generated JSON context, without null values, and the text passes through the scope's `Redact`.

- **Two errors, as planned.** The file's `error` says why no reviewer ran at all ("No reviewer: Recording:Review:Anthropic:ApiKey is not set (…)"); a case's `error` says why its review is missing ("Anthropic did not review case 2: …").
- **A case whose steps cannot be read** (no step source, or Testiny unreachable) is `unreviewed`, without steps (`RecordingReviewBuilder.Unreadable`).
- **A test without a `[TestCase]`** gets no review.

### 2. The checks without a model

`RecordingReviewBuilder.Review` compares the case's steps with the timeline's steps, as specified. The verdict of a step is decided in this order (`StepVerdictOf`): not narrated, then no expected result (`no-expectation`), then no verification (`uncovered`), then the reviewer's verdict, else `unreviewed`. Each step's failed verifications are counted and named in its checks. The case's verdict follows (`CaseVerdictOf`).

When no reviewer judged the steps, the summary is written from the checks, e.g. "The test does not narrate steps 2 and 4; step 3 makes no verification.". `NeedsReviewer` skips the call when no step has both an expected result and a verification.

### 3. The model's review: contract and Claude implementation

- **The contract** in Abstractions: `IRecordingReviewer`, `IRecordingReviewerProvider`, `RecordingReviewRequest`, `RecordingMedium`, `ReviewedStep`, `ReviewedEvent`, `RecordingReview`, `StepReview`, `StepVerdict`, `ReviewUsage` and `RecordingReviewException`, one file each, as specified.
- **The library** `src/Libraries/Testing/UI.Automation.Review.Anthropic` (`42.Testing.UI.Automation.Review.Anthropic`, packable, with `package-readme.md`) uses the official `Anthropic` NuGet package, version 13.17.0 (added to `Directory.Packages.props`). Its parts:
  - `AnthropicReviewOptions` with `Validate`, whose messages name each key under its section path and the `UITESTS_` variable of the key;
  - `AnthropicRecordingReviewerProvider`;
  - `AnthropicRecordingReviewer`;
  - `ReviewPrompt`: the system prompt, the brief, the schema and the parser.
- **The call** goes through the beta Messages endpoint (`client.Beta.Messages.Create`), because server-side fallbacks (`fallbacks: "default"`, beta `server-side-fallback-2026-07-01`) are beta. Its parts:
  - the system prompt as a cached text block (`BetaCacheControlEphemeral`);
  - the brief as the user message;
  - `BetaThinkingConfigAdaptive`;
  - `BetaOutputConfig` with the effort and the JSON schema.

  A stop reason of `refusal` or `max_tokens` (read through `StopReason.Raw()`) is a `RecordingReviewException`.
- **Authentication.** With API version `2026-10-21` the SDK sends the key as `Authorization: Bearer`, not `x-api-key`. The test checks that the key travels, not the header's name.
- **The prompt** differs from the spec in two details, both found while writing it:
  - The brief does not carry a verification's `value`. The verification's text has the checked value already, and an action's value would only add tokens.
  - The case and the recording are wrapped in `<case>` and `<recording>`, which the instructions declare data. The test texts come from the repository, but the expected results come from Testiny, where anyone with access can write.

### 4. The runtime

- **Settings:** `Recording:Review` (`RecordingReviewSettings`: `Enabled`, `Reviewer`), bound with the rest of `Recording`; the reviewer's own section (`Recording:Review:Anthropic`) is handed to its provider. Its `ApiKey` is a secret by name, so the redaction of the settings covers it.
- **Setup and session:**
  - `IUiAutomationSetup.RecordingReviewerProviders` and `AutomationSessionOptions.RecordingReviewerProviders` hand the providers to the session.
  - `RecordingReviewerFactory` creates the reviewer, with the reason when there is none (`RecordingReviewerChoice`).
  - The session has `RecordingReviewer`, `ReviewsRecordings` and `ReviewerUnavailable`, and `LogReview` writes `reviews.jsonl`: one line per case with the verdict, the counts, the summary, the steps with gaps (each with its gaps, or its checks when a model did not name any), the model and the error.
- **The scope:** `ReviewRecordingAsync` runs after the timeline and before publishing, for a page (`RecordingMedium.Page`) and a terminal (`RecordingMedium.Terminal`) alike. The timeline the scope wrote is kept for it (`writtenTimeline`). `PublishRecordingAsync` also hands `ArtifactKind.Review`.

### 5. The scripts and pipelines

- **`Record-Tests.ps1`:**
  - The key is optional: `UITESTS_Recording__Review__Anthropic__ApiKey`, or `Recording:Review:Anthropic:ApiKey` of the user secrets, passed into the container like the Testiny key. Without it, a warning.
  - The table gets a **Review** column from `reviews.jsonl`: `covered`, `3/5 backed · 2 gaps` or `not reviewed`, with `(checks only)` when no model judged.
  - Under the table, **Gaps of the QA reviews**, one line per gap.
  - A gap does not fail the script.
- **The recording profiles** of both projects turn the review on and name the model. Both setups list `AnthropicRecordingReviewerProvider`.
- **`Platform.UI.Admin.Recordings.yml`** passes `secrets.UITESTS_ANTHROPIC_API_KEY` of `ui-admin-automation` to the step that records, and drops it when empty.
- **`Platform.Cli.AutomationTests.yml`:**
  - takes the same secret as a new optional `workflow_call` secret, and gives it to the `Run` step only with `record`;
  - unsets it before the tests start, like the other secrets;
  - masks it in the result files (the existing rule for `UITESTS_*__APIKEY`);
  - counts the reviewed cases, the covered ones and those with gaps in the job summary;
  - removes `review.json` and `reviews.jsonl` from a failed run's artifact, with the recordings.

  `Platform.Cli.Recordings.yml` inherits the secrets, so it needed no change.

### 6. The player: a Review tab

- **`recording-set.js`:**
  - `.review.json` and a run's `review.json` are a set's `review`;
  - `readReview` checks the schema;
  - `reviewOf` gives the tab's rows, with every verdict mapped to a known one (`StepVerdicts`, `CaseVerdicts`), so a class name never comes from the file;
  - `countsText` writes "3 of 5 steps backed · 2 gaps".
- **`player.js` and `index.html`:** the third tab, **Review**, between Steps and Log. It shows who reviewed, with "A model's review: read it as a pointer, not a verdict.", or why only the checks ran. Each case and step is shown as specified, and a step's head seeks the video to its first row.
- **`player.css`:** the review's styles. On a wide screen the panel scrolls like the steps.
- **A fix of phase 4's helper probe.** On `localhost` the page asked `/testiny/status` of any server, so the docs' own dev server logged a connection refused by the page's policy. It now asks only when its policy allows `connect-src 'self'`, which only the helper sets.

### 7. Cost and time

Measured once, through Claude Code headless (whose system prompt is its own, so the call itself is a little smaller):

- the brief of TC-112, a 5-step case, was about 3,200 characters;
- with the instructions, about 4,300 input tokens;
- 970 output tokens, 300 of them thinking;
- 7 s.

At Claude Sonnet 5.5's prices ($2 and $10 per million tokens, the instructions cached after the first call) that is about $0.02 per test. Longer cases are more. The estimate in the docs is $0.02–0.05 per test, $5–12 for all 245 admin UI cases. The spec's $0.03–0.05 and $15–25 for both suites stand.

### 8. Docs

- **The library's readme:**
  - the new package and its dependency;
  - the recording contracts in Abstractions;
  - `RecordingReviewerProviders` of the setup;
  - the `Review:*` keys of `Recording`;
  - `review.json` among the files and the published names;
  - a section **QA review** (the checks, the reviewer, without a reviewer, the file, `reviews.jsonl`, the Claude settings, the call, the instructions, cost and time, tests);
  - the Review tab under "Watching".
- **`automation-tests.md` of the admin UI:** the optional key, the review step and the report's column and gaps, the routine's step on gaps, the full refresh with the secret, and "Watching".
- **`automation-tests.md` of the CLI:** `review.json` among the files, the local run, and publishing with the secret.
- **`docs/github/workflows.md` and `CLAUDE.md`:** the review in the two recording pipelines and the new library.

## Findings for Later

- **The secret.** Nothing in this phase ran against the Claude API itself: there is no key in the repository's environments yet. `UITESTS_ANTHROPIC_API_KEY` must be added to `ui-admin-automation` and `cli-automation` (and a developer's key to the user secrets, `Recording:Review:Anthropic:ApiKey`) before the first reviewed recording. Until then every review has the checks only.
- **The 239 admin UI sets and the CLI sets published before** have no review. The next recording of each test, or the full refresh, adds one. A review alone cannot be added to a published set: the publisher skips a set whose video is there.
- **A review is not a test.** A gap fails nothing, and a model can be wrong in both directions. The report's gaps are for a person to read. A gap worth closing becomes a verification in the test, and its next recording shows it closed.
