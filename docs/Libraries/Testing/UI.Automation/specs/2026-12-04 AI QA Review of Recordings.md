# AI QA Review of Recordings

> **Status:** agreed plan, before implementation. It details phase 6 of [Recording Mode with Narrated Test Videos](2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md) (section 8.3, "The QA review"). Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Problem

A recording shows what a test did and what it checked. It does not say whether the checks are enough. QA has to compare each step of the Testiny case with the verifications of the recording, by eye, for 514 cases (245 of the admin UI, 269 of the CLI). That comparison is what section 8.3 of the plan gives to an agent:

> An agent reads `timeline.json` and the case's Testiny steps; it does not need the video. It reports each step: what the case promises, which verifications back it, and the gaps ("step 6 promises the URL gets `q=key:…`; no verification of the URL in step 6"). The timeline makes this a cheap text review. The recording script can run it and add the result to its list.

Some gaps need no judgment: a case step the test never narrates, or a narrated step without a verification. The rest does: whether "`the detail › text "Unsaved changes" is visible`" backs "*"Unsaved changes" is shown*", and what the step promises that nothing checks.

## Current State

- **The timeline** (`src/Libraries/Testing/UI.Automation.Runtime/src/Recording/`): `RecordingTimeline` (`42.ui-automation.timeline.v1`) holds the test, the run, the steps (`TimelineStep`: the case step's number, title, expected result, outcome, events) and the events before the first step. A `TimelineEvent` is an action or a verification with its generated text, the test's `Because` sentence, the value, whether it passed and the error. A browser recording builds it from the trace (`TimelineBuilder`), a terminal recording from its runs and checks (`TerminalTimeline`).
- **The case's steps.** `TestCaseStepCatalog` (the session's `CaseSteps`) reads each linked case once through the reporter providers that are `ITestCaseStepSourceProvider`s (Testiny: `TestinyStepSource`): `TestCaseDetails` with the title, the link and every step's action and expected result. The timeline carries only the expected results of the steps the test narrates.
- **The end of a recorded test** (`TestScope.EndCoreAsync`, `TestScope.cs:674`): `WriteTimelineAsync` or `WriteTerminalRecordingAsync` writes `timeline.json` and the captions; for a passing test `PublishRecordingAsync` hands the files to every `ITestRecordingPublisher`, and `AutomationSession.LogPublications` appends each published case to `recordings.jsonl` of the run.
- **Publishing** (`TestinyRecordingPublisher`): a fixed list of the set's files, each uploaded as `case-<id>-<yyyyMMdd>-<commit><suffix>`, the video last; a set whose video is there already is not uploaded again.
- **The recording runs.** The admin UI records through `scripts/Record-Tests.ps1` (in the Playwright image, 4 tests at a time: `Execution:MaxParallelTests`), which prints a Markdown table of the cases from `results.jsonl` and `recordings.jsonl` for the PR description; `Platform.UI.Admin.Recordings.yml` runs it from `main`. The CLI records through `Platform.Cli.AutomationTests.yml` with `record`, called by `Platform.Cli.Recordings.yml`.
- **The player** (`docs/42for.net/public/tools/recording-player/`): sets of files grouped by `recording-set.js` (`classify`, `groupFiles`), a side panel with the tabs Steps and Log, no network except the local Testiny helper.
- **No Claude API anywhere in the repository**: no `Anthropic` package, no key in the environments.

## Proposed Changes

Decisions taken on 2026-12-04: the review runs **through the Claude API in the recording run**, so it is part of each published set; it is **published to Testiny and shown in a Review tab of the player**; the model is **Claude Sonnet 5.5** (`claude-sonnet-5-5`), a setting.

### 1. The review of a recorded test: `review.json`

For each recorded test that passed, with `Recording:Review:Enabled`, the scope writes `review.json` next to `timeline.json`. Schema `42.ui-automation.review.v1`:

```json
{
  "schema": "42.ui-automation.review.v1",
  "test": { "id": "…", "class": "…", "method": "…", "displayName": "…" },
  "commit": "6eeca7d…",
  "reviewedAt": "2026-12-04T10:12:00+00:00",
  "reviewer": { "name": "Anthropic", "model": "claude-sonnet-5-5", "inputTokens": 3912, "outputTokens": 2210 },
  "error": null,
  "cases": [
    {
      "system": "testiny", "id": "112", "title": "…", "url": "https://app.testiny.io/2SP/testcases/tc/112",
      "verdict": "gaps",
      "summary": "Steps 1–3 and 5 are backed; step 4 never checks the URL's q parameter.",
      "counts": { "steps": 5, "covered": 4, "partial": 1, "uncovered": 0, "notNarrated": 0, "noExpectation": 0, "unreviewed": 0 },
      "steps": [
        {
          "number": 4, "action": "Click \"Apply\"", "expected": "The URL gets q=key:…; the grid shows …",
          "narrated": true, "verifications": 2, "failedVerifications": 0,
          "verdict": "partial",
          "evidence": ["the grid has 3 rows"],
          "gaps": ["Nothing checks that the URL gets q=key:…"],
          "checks": []
        }
      ],
      "extraSteps": []
    }
  ]
}
```

- **One entry per linked case** (tests link one case today; the shape does not assume it).
- **Step verdicts:** `covered` (the verifications back everything the step promises), `partial` (some of it), `uncovered` (none of it, or no verification at all), `not-narrated` (the test has no `Step(n, …)` for the case step), `no-expectation` (the case step promises nothing to check), `unreviewed` (verifications exist, but no model judged them).
- **Case verdict:** `covered` when every step is `covered` or `no-expectation`; `gaps` when a step is `partial`, `uncovered` or `not-narrated`; `unreviewed` otherwise.
- **`checks`** are the findings without a model (section 2); `evidence` and `gaps` are the model's, `evidence` quoting the verifications as the timeline words them.
- **`error`**: why the model's part is missing (no key, a refusal, a timeout, an answer that did not parse). The checks are there in any case.
- **`extraSteps`**: steps of the test that name no case step, or a number the case does not have.
- The file passes through the scope's `Redact` like every artifact text. Its inputs are the timeline's texts, which are redacted already.

### 2. The checks without a model

`RecordingReviewChecks` (Runtime, `Recording/Review/`) compares the case's steps with the timeline's steps:

- a case step without a narrated test step: `not-narrated`, check "The test does not narrate this step.";
- a narrated step without a verification: check "The step makes no verification."; its verdict is `uncovered` unless the case step has no expected result;
- a failed verification (only in a failing test, which is not reviewed today, but the checks do not assume it);
- a test step whose case step number is missing or outside the case: `extraSteps`.

The checks also decide the verdicts the model cannot change: `not-narrated` stays, and a step with no verification cannot be `covered`.

### 3. The model's review: contract and Claude implementation

**Contract** (Abstractions, engine-neutral, like the reporters):

```csharp
public interface IRecordingReviewerProvider
{
    string Name { get; }   // the section Recording:Review:<Name>, e.g. Anthropic
    IRecordingReviewer CreateReviewer(IServiceProvider services, IConfiguration section);   // throws naming the missing setting
}

public interface IRecordingReviewer
{
    string Name { get; }
    string Model { get; }
    Task<RecordingReview> ReviewAsync(RecordingReviewRequest request, CancellationToken cancellationToken = default);
}

public sealed record RecordingReviewRequest(TestIdentity Test, RecordingMedium Medium, TestCaseDetails Case, IReadOnlyList<ReviewedEvent> Preparation, IReadOnlyList<ReviewedStep> Steps);
public enum RecordingMedium { Page, Terminal }
public sealed record ReviewedStep(int? CaseStep, string Title, string Outcome, IReadOnlyList<ReviewedEvent> Events);
public sealed record ReviewedEvent(bool IsVerification, string Text, bool Passed, string? Because = null, string? Value = null, string? Error = null);
public sealed record RecordingReview(string Summary, IReadOnlyList<StepReview> Steps, ReviewUsage? Usage = null);
public sealed record StepReview(int Number, StepVerdict Verdict, IReadOnlyList<string> Evidence, IReadOnlyList<string> Gaps);
public enum StepVerdict { Covered, Partial, Uncovered, NoExpectation }
public sealed record ReviewUsage(long InputTokens, long OutputTokens, long CacheReadInputTokens, long CacheCreationInputTokens);
public sealed class RecordingReviewException(string message, Exception? inner = null) : Exception(message, inner);
```

**The Claude reviewer**: a new library, `src/Libraries/Testing/UI.Automation.Review.Anthropic` (`42.Testing.UI.Automation.Review.Anthropic`, packable, on the official `Anthropic` NuGet package), with unit tests in its `test/`:

- `AnthropicRecordingReviewerProvider` (`Name` `Anthropic`), binding `Recording:Review:Anthropic` to `AnthropicReviewOptions`:

  | Setting | Default | Meaning |
  |---|---|---|
  | `ApiKey` | — | The Claude API key; required. User secrets or `UITESTS_Recording__Review__Anthropic__ApiKey`. |
  | `Model` | `claude-sonnet-5-5` | The model. |
  | `Effort` | `high` | `low` … `max`: how hard the model thinks. |
  | `MaxTokens` | `16000` | The cap of the answer, thinking included. |
  | `TimeoutSeconds` | `180` | One call, retries not included. |
  | `MaxRetries` | `2` | The SDK's retries of rate limits, overloads and connection errors. |
  | `BaseUrl` | the SDK's | For a proxy. |

- `AnthropicRecordingReviewer`: one Messages API call per case (`client.Beta.Messages.Create`):
  - **system prompt** (`ReviewPrompt.System`, a constant, cached with `cache_control`): the reviewer's role, the verdicts, what counts as evidence (a verification only; an action is no check; a `Because` sentence is the test's claim, the generated text is what was checked), quote evidence verbatim, one short gap per unchecked promise, no invented checks, the steps that need no judgment are given;
  - **user message** (`ReviewPrompt.Brief`): the medium (a web page in a browser, or the command-line tool in a terminal), the case (title, each step's action and expected result), and what the test did per step (the actions and verifications in order, each verification with ✔/✘, its text, its `Because` and its value);
  - **structured output** (`output_config.format`, a JSON schema): `{ "summary": string, "steps": [ { "number": integer, "verdict": "covered"|"partial"|"uncovered"|"no-expectation", "evidence": [string], "gaps": [string] } ] }`;
  - adaptive thinking (Claude Sonnet 5.5 thinks by default), `output_config.effort` from the settings;
  - **server-side fallbacks** (`fallbacks: "default"`, beta `server-side-fallback-2026-07-01`): a policy decline is re-served by a fallback model in the same call; a refusal that remains is a `RecordingReviewException`;
  - `ReviewPrompt.Parse` reads the answer: steps outside the case are dropped, a missing step stays without a model verdict, texts are trimmed and capped (`evidence` and `gaps` at 10 items of 400 characters, the summary at 1,000).
- The `AnthropicClient` gets its `HttpClient` from the provider (tests give a fake handler), `MaxRetries` and `Timeout` from the settings.

### 4. The runtime

- **Settings:** `Recording:Review` (`RecordingReviewSettings`): `Enabled` (default `false`) and the reviewers' sections `Recording:Review:<Name>`. Validated: nothing to check beyond the providers' own messages.
- **Providers:** `IUiAutomationSetup.RecordingReviewerProviders` (default none) and `AutomationSessionOptions.RecordingReviewerProviders`. In recording mode with `Recording:Review:Enabled`, the session creates the reviewer of the first provider whose section exists (`RecordingReviewerFactory`). A provider that refuses its section (no key) leaves a warning; the reviews then have the checks only. A run that reviews nothing because no provider is configured logs that once.
- **The scope:** after `timeline.json` of a passing test and before publishing, `ReviewRecordingAsync`:
  1. reads each linked case's details (the catalog has them cached);
  2. runs the checks;
  3. asks the reviewer (unless no step has a verification to judge), catching every failure into `error`;
  4. merges the verdicts (section 2 decides what the model cannot change) and writes `review.json` (`ArtifactKind.Review`, new);
  5. appends one line per case to `reviews.jsonl` of the run (`AutomationSession.LogReview`): the test, the case, the verdict, the counts, the summary, the gaps by step, the reviewer and the error.

  A review that fails never fails the test or stops publishing.
- **Publishing:** `TestinyRecordingPublisher` adds `review.json` as `<base>.review.json` ("QA review"), uploaded before the video. `PublishRecordingAsync` also hands `ArtifactKind.Review`.

### 5. The scripts and pipelines

- **`Record-Tests.ps1`**: the key from `UITESTS_Recording__Review__Anthropic__ApiKey` or `Recording:Review:Anthropic:ApiKey` of the project's user secrets, passed into the container like the Testiny key; without it a warning ("the reviews have the checks only"). The table gets a **Review** column from `reviews.jsonl` (`covered`, `4/5 · 1 gap`, `checks only`), and under the table a **Gaps** list (case, step, gap) for the PR description.
- **The recording profiles** of both projects turn the review on (`Recording:Review:Enabled`).
- **The setups** (`PlatformAutomationSetup`, `CliAutomationSetup`) list `AnthropicRecordingReviewerProvider`.
- **`Platform.UI.Admin.Recordings.yml`** passes `secrets.UITESTS_ANTHROPIC_API_KEY` of the environment `ui-admin-automation` as `UITESTS_Recording__Review__Anthropic__ApiKey`; **`Platform.Cli.AutomationTests.yml`** passes the same secret of `cli-automation` when `record` is on (a new optional secret input for callers). Without the secret the reviews have the checks only.
- **`Platform.Cli.Recordings.yml`**: its summary gets the same review column when it lists the cases.

### 6. The player: a Review tab

- `recording-set.js`: `.review.json` and `review.json` are the set's `review`; `readReview(text)` checks the schema (`42.ui-automation.review.`); `reviewOf(review)` gives the rows: per case its verdict, summary and counts, per step the number, verdict, expected result, evidence, gaps and checks, all as text.
- `player.js`: a third tab, **Review**, shown when the set has one: the case's verdict and summary, then each step with a verdict badge, what it promises, the evidence (✔), the gaps (⚠) and the checks. A step's number seeks the video to that step. Every text goes in through `textContent` (the model's words are data).
- The local Testiny helper serves `.review.json` already (it is `.json`).
- Node tests for `classify`, `readReview` and `reviewOf`.

### 7. Cost and time

- **Tokens per case**: the system prompt (about 1,200, cached after the first call in 5 minutes), the brief (1,500–4,000), the answer with thinking (1,500–4,000).
- **Price** of Claude Sonnet 5.5 ($2 / $10 per million tokens): about **$0.03–0.05 per test**; a PR of a few tests costs cents, a full refresh of both suites (514 tests) about **$15–25**.
- **Time**: one call per test, about 10–40 s, while the other tests run (4 at a time in the admin UI's recording run).
- The counts of each call are in `review.json` (`reviewer.inputTokens`, `outputTokens`).

### 8. Docs

- The library's readme: a section "QA review" (settings, the file, the verdicts, the cost) and the new library in the package list.
- `automation-tests.md` of both projects: the review in the routine, the key, the column and the gaps of the report.
- `CLAUDE.md` (the libraries and the two projects), `docs/github/workflows.md` (the new secret).
- A review of the phase in `specs/reviews/`.

### 9. Tests

- **Runtime:** the checks (every verdict and the extra steps), the merge with a model's review, the scope writing `review.json` and `reviews.jsonl` with a fake reviewer, a failing reviewer giving `error` and the checks, the publisher's new file.
- **Review.Anthropic:** the brief and the system prompt, the request through a fake HTTP handler (model, effort, schema, cached system prompt, fallbacks), the parsing (unknown steps, caps, a refusal, broken JSON), the provider's settings and errors.
- **Player:** `node --test test/`.
- **End to end:** a preview recording of a few admin UI cases (`Record-Tests.ps1 -Preview`) with and without a key.
