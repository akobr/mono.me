# The tHolistic contract: a sketch

> **Status:** a sketch of 2026-12-20 for [the investigation of tHolistic beyond .NET](tholistic-languages.md). Nothing here is built, and names and fields may change. Once taken, each schema would get a version, as `timeline.json` has (`42.ui-automation.timeline.v1`), and conformance vectors, as Storyteller has ([conformance.md](../../../Platform/Storyteller/conformance.md)).

The contract is a set of files. A capture package writes them in the test process, in any language. The core reads them in CI and makes recording sets out of them. Three of the files are new and sketched here:

| File | Written by | Read by | What it grows from |
|---|---|---|---|
| The test identity, inside the manifest | The capture package | The core, the service, the player | `TestIdentity` (Abstractions), `TimelineTest` |
| `run.jsonl`, the run manifest, one per run or shard | The capture package | The core | `results.jsonl` (`ResultsFile`): `TestRunDescriptor`, `TestResultReport`, `TestRunProperties` |
| `events.jsonl`, the event log, one per attempt of a test | The capture package | The core | The terminal recorder's entries (`TerminalEntry`, `TerminalRun`, `TerminalLine`), which live only in memory today and in `recording.log` as text |

Playwright writes the other inputs, `trace.zip` and the video. The outputs exist already: the recording sets with `timeline.json`, `review.json`, the captions and the video ([chapter 09](guide/09-recordings.md#recording-sets-and-their-names)). [What changes downstream](#what-changes-downstream) lists what they would need.

## Common rules

- **JSON**, UTF-8 without a BOM, with camelCase keys. `run.jsonl` and `events.jsonl` are JSON Lines: one object per line, appended while the run goes on, so that a crashed run keeps what it did, as `results.jsonl` does today.
- **Readers ignore unknown keys.** An added field keeps the schema's version, and a removed or changed field needs a new one. A schema is named `tholistic.<name>.v<major>`.
- **Times:**
  - a time of day is ISO 8601 in UTC with milliseconds, `2026-12-20T10:15:02.317Z`;
  - a duration is a number of milliseconds, in a key that ends in `Ms`.
- **Paths** in a manifest are relative to the folder of its `run.jsonl`, with `/`. A path into the repository is relative to the repository's root.
- **No secrets.** Neither the manifest nor the event log holds a secret value:
  - the package redacts known secrets before it writes a line of these two files;
  - the manifest names where the secrets are, so that the core can redact the trace too ([Redaction](#redaction));
  - a user is a hash of the e-mail address, as `TestRunProperties.User` is today.

## 1. The test identity

The identity names a test across runs, languages and machines. It is the key of a test's history: its recordings, its results and its comparisons.

```json
{
  "id": "shop-e2e/checkout.spec.ts/Checkout/pays with a saved card",
  "suite": "shop-e2e",
  "path": ["checkout.spec.ts", "Checkout", "pays with a saved card"],
  "variant": null,
  "title": "pays with a saved card",
  "labels": ["@smoke"],
  "cases": [{ "system": "testiny", "id": "181" }],
  "source": {
    "path": "e2e/checkout.spec.ts",
    "line": 27,
    "hash": "sha256:9c1e…",
    "hashOf": "text"
  }
}
```

| Field | Required | Meaning |
|---|---|---|
| `id` | Yes | The canonical key: `suite`, the parts of `path` and the `variant`, joined by the rules below. It is stable across runs and unique in a run |
| `suite` | Yes | The suite the test belongs to: a .NET assembly, a Playwright Test configuration's `name` (or the package's name), a pytest root, a Maven or Gradle module |
| `path` | Yes | The names that lead to the test, the outermost first: a file and its `describe` titles, a module and its class, a class and its method |
| `variant` | No | The name of one instance of a data-driven test: a `$name` of a JSON model, a pytest id, a JUnit display name. Never its position |
| `title` | Yes | What a person reads |
| `labels` | No | The test's categories and tags |
| `cases` | No (level 2) | The cases the test automates: `system` (`null` means every system, as `TestCaseLink` has it) and the `id` as the test writes it. The core makes it canonical for its system, for example the digits of `TC-181` for Testiny |
| `source` | No | Where the test is: `path` from the repository's root and `line`; `hash` of its source and `hashOf`, how the hash was made (`tokens`: the tokens without comments and layout, as Roslyn gives them today; `text`: the text with LF line ends and no trailing spaces). Two hashes compare only when their `hashOf` is the same |

**The rules of `id`:**

- **Its parts.** Each part of `suite`, `path` and `variant`:
  1. is normalized to Unicode NFC;
  2. has each run of whitespace turned into one space;
  3. is trimmed;
  4. has `%` written as `%25` and `/` as `%2F`.

  Then the parts are joined by `/`.
- **.NET keeps its ids.** Today's ids (`TestIdentityFactory.CreateId`: `<Assembly>/<Class>/<Method>[/<DisplayName>][#<hash>]`) are already stable, so the .NET package keeps them and its recordings keep their history.
- **Never a position.** A part that is only a position is refused at levels 2 and 3, and warned about at level 1: JUnit's `[1]`, a row index, a pytest id that is just a number. The package asks for a name instead: JUnit's `@ParameterizedTest(name = …)`, pytest's `ids=`, a `$name`.
- **The browser is not part of the identity.** A Playwright Test project, or pytest-playwright's browser parameter, is the result's `project`, not part of `id`, so the same test on two browsers has one identity and two recordings.
- **The key of a test's recordings.** `key` is the first 12 hexadecimal digits of the SHA-256 of `id`, a line feed and `project`.
  - **Without a case**, a test's sets are named `test-<key>-<yyyyMMdd>-<commit7><suffix>` and kept in the store's folder `_tests/<key>/`. A case id cannot start with `_`, so these folders never meet the `<case id>/` folders of today.
  - **With a case**, a set keeps today's name, `case-<id>-<yyyyMMdd>-<commit7><suffix>`, and a variant of a test adds its name after the commit, `case-<id>-<yyyyMMdd>-<commit7>-<variant><suffix>`, with `_` for each `-` of the variant ([`RecordingSetName`](../../../../src/Libraries/Testing/UI.Automation.Abstractions/src/RecordingSetName.cs)). So two variants that link one case have a set each, and the name is still read from its end.

**How each runner fills it:**

| | TUnit (.NET) | Playwright Test (TypeScript, JavaScript) | pytest with pytest-playwright | JUnit 5 |
|---|---|---|---|---|
| `suite` | The assembly | The configuration's `name`, else the package's name | The root's folder name, or an option in `pytest.ini` | The module (its artifact id) |
| `path` | The class's full name, the method | The file relative to `testDir`, the `describe` titles, the test's title (`titlePath()`) | The node id's file, class and function | The class's full name, the method |
| `variant` | The data row's display name (the `$name` of a JSON model) | None: a generated test has a title of its own | The parametrize id without the browser | The invocation's display name |
| Result's `project` | The run's browser | `testInfo.project.name` | The `browser_name` fixture | A setting of the package |
| `cases` | `[TestCase]`, `$case` | An annotation `{ type: "case", description: "testiny:181" }` | A marker `@pytest.mark.case("181", system="testiny")` | An annotation `@TestCase("181")` |
| `source` | The file, the line, `tokens` | `location`, `text` | `inspect`, `text` | The file and the line when the package can find them, else none |

## 2. The run manifest: `run.jsonl`

One file per run, in the run's folder. A sharded run writes one per shard with the same `runId`, and the core merges them.

- The **first line** is the run, with its planned tests.
- A **`result` line** is added for each attempt of a test as it ends.
- The **last line** is `end`. Without it, the core knows that the run stopped before its end.

The lines below are spread over several lines here to be read; in the file each is one line.

**The run line:**

```json
{
  "kind": "run",
  "schema": "tholistic.run.v1",
  "runId": "github-12345678-1",
  "startedAt": "2026-12-20T10:15:00.120Z",
  "producer": {
    "language": "typescript",
    "runner": "playwright-test",
    "runnerVersion": "1.64.0",
    "package": "@tholistic/playwright",
    "packageVersion": "0.1.0",
    "playwrightVersion": "1.64.0"
  },
  "capabilities": ["recordings", "cases", "steps"],
  "source": {
    "repository": "https://github.com/acme/shop",
    "commit": "3a6b6db2f0c4e8a1b9d7c6e5f4a3b2c1d0e9f8a7",
    "branch": "feat/saved-cards",
    "pullRequest": "412",
    "baseCommit": "85e19d174b2a3c4d5e6f708192a3b4c5d6e7f809"
  },
  "environment": {
    "target": "https://staging.shop.example",
    "profile": "staging",
    "ci": { "provider": "github", "buildId": "12345678", "buildUrl": "https://github.com/acme/shop/actions/runs/12345678" },
    "os": "linux"
  },
  "shard": { "index": 1, "total": 4 },
  "seed": "20261220",
  "caseSystem": "testiny",
  "redaction": {
    "environment": ["E2E_PASSWORD", "SHOP_API_KEY"],
    "patterns": ["(?i)bearer [a-z0-9._-]+"]
  },
  "tests": [
    { "id": "shop-e2e/checkout.spec.ts/Checkout/pays with a saved card", "suite": "shop-e2e", "path": ["checkout.spec.ts", "Checkout", "pays with a saved card"], "title": "pays with a saved card", "cases": [{ "system": "testiny", "id": "181" }] }
  ]
}
```

| Field | Required | Meaning |
|---|---|---|
| `runId` | Yes | Unique per run: a GUID, or the CI's run id and attempt. Shards of one run share it |
| `producer` | Yes | The language, the runner and its version, the package and its version, and the version of Playwright |
| `capabilities` | Yes | What the files hold: `recordings`, `cases`, `steps`, `events`, `sourceHash`. The level of integration follows from them (below) |
| `source` | Yes | The repository's URL without credentials; the full `commit`; `branch`; `pullRequest` and its `baseCommit` (the merge base the comparison starts from), when the run belongs to one |
| `environment` | No | `target` (a URL without its query), `profile`, the CI's provider, build id and link, `os`, the `machine`. These are the run's keys of `TestRunProperties` today |
| `shard` | No | This shard's `index` (from 1) and the `total` |
| `seed` | No | The seed of the run's data, so that a run can be repeated with the same data |
| `caseSystem` | No (level 2) | The system whose cases the tests link, as `Reporting:CaseSystem` is today |
| `redaction` | No | The names of the environment variables whose values are secrets, and patterns of secrets. Never the values ([Redaction](#redaction)) |
| `tests` | Yes | The planned tests: their identities, in the order of their `id` |

**A result line**, one per attempt of a test:

```json
{
  "kind": "result",
  "test": "shop-e2e/checkout.spec.ts/Checkout/pays with a saved card",
  "project": "chromium",
  "attempt": 1,
  "outcome": "passed",
  "startedAt": "2026-12-20T10:15:04.002Z",
  "durationMs": 8421,
  "failure": null,
  "artifacts": [
    { "kind": "trace", "path": "checkout-pays-chromium/trace.zip" },
    { "kind": "video", "path": "checkout-pays-chromium/video.webm", "clock": "screencast" },
    { "kind": "events", "path": "checkout-pays-chromium/events.jsonl" }
  ],
  "properties": { "browser": "chromium", "browserVersion": "140.0", "viewport": "1280x800", "user": "sha256:4f2a…" }
}
```

| Field | Required | Meaning |
|---|---|---|
| `test` | Yes | The test's `id` |
| `project` | No | The browser project, or another dimension the same test runs in |
| `attempt` | Yes | From 1. The core treats the last attempt as the test's result, as a reporter does today, and publishes its recording |
| `outcome` | Yes | `passed`, `failed`, `skipped`, `blocked`, `timeout` or `cancelled` (`TestOutcome`) |
| `failure` | No | `message`, `type`, `stack`, and `location` (`path`, `line`) |
| `artifacts` | No | Each file with its `kind`: `trace`, `video`, `events`, `input` (the resolved input model), `output` (the output model), `screenshot`, `log` or `attachment`. The two models are decisions 11 and 12 of [the plan](tholistic-plan.md#decisions); the .NET runtime writes them today as `input.json` and `output.json` (`ArtifactKind.InputModel` and `OutputModel`, the schemas `42.ui-automation.input.v1` and `42.ui-automation.output.v1`; [the reference](readme.md#input-and-output-models)). A video's `clock` tells how it aligns with its trace: `screencast` (on the trace's `Page.screencastStart`, as the timeline does today) or `recordVideo` (to be designed) |
| `properties` | No | The attempt's keys of `TestRunProperties`: browser, device, user and the like |

**The end line:**

```json
{ "kind": "end", "endedAt": "2026-12-20T10:21:40.880Z", "counts": { "passed": 41, "failed": 1, "skipped": 2 } }
```

**The capabilities and the levels:**

> **Replaced on 2026-12-20** by the five levels of decision 13 of [the plan](tholistic-plan.md#decisions). The contract's spec renumbers the table and the notes of the fields ("level 2"), and adds the capabilities of the new levels: `input` and `output` for the models of each attempt, and `state` for declared prerequisites.

| Level | Capabilities | What the core makes of them |
|---|---|---|
| 1. Scripts only | `recordings` | Recording sets per test (by `key`); a timeline from the trace; captions; the comparison with the base |
| 2. Scripts and test management | Also `cases`, `steps` | Recording sets per case; chapter cards with the expected results; the run-time checks of the case's steps; results reported to the case system |
| 3. Full integration | Also `events`, `sourceHash` | The events of every surface on one timeline; the AI review of each step; the freshness of a recording against its source |

## 3. The event log: `events.jsonl`

One file per attempt of a test, appended by the capture package while the test runs. The browser's actions and checks stay in Playwright's trace. The log holds what the trace cannot:

- the steps of the test, with their numbers in the case;
- the sentences of `because`;
- the other surfaces: commands in a terminal, HTTP calls (such as curl), MCP calls;
- the checks made outside the browser.

**Steps.** The package's step API writes each step twice: as a `tracing.group` when a page is open, and as a `step` event. The core takes the steps from the log when the attempt has one. Otherwise it takes them from the trace's groups, as for a level 1 project that uses plain `test.step`.

```jsonl
{"kind":"start","schema":"tholistic.events.v1","test":"platform-journeys/ConfigurationJourneys/Config_SetInAdmin_ExportedBySform","project":"chromium","attempt":1,"at":"2026-12-20T10:15:04.010Z"}
{"kind":"mark","name":"screencast-start","at":"2026-12-20T10:15:04.388Z"}
{"kind":"step","number":1,"title":"Set the value in the admin UI","at":"2026-12-20T10:15:04.402Z"}
{"kind":"step","number":2,"title":"Export the configuration with sform","at":"2026-12-20T10:15:09.950Z"}
{"kind":"command","surface":"terminal","at":"2026-12-20T10:15:09.961Z","durationMs":1840,"commandLine":"sform story config export rst.crm --format env","cwd":"/tmp/run-1","variables":["SFORM_HOME"],"exitCode":0,"lines":[{"atMs":312,"stream":"out","text":"CRM__TIMEOUT=30"}]}
{"kind":"because","text":"The exported value is the one set in the admin UI","at":"2026-12-20T10:15:11.803Z"}
{"kind":"verification","surface":"terminal","text":"the export holds CRM__TIMEOUT=30","passed":true,"expected":"CRM__TIMEOUT=30","actual":"CRM__TIMEOUT=30","at":"2026-12-20T10:15:11.805Z","durationMs":1}
{"kind":"step","number":3,"title":"Read it through the API","at":"2026-12-20T10:15:11.810Z"}
{"kind":"http","surface":"http","at":"2026-12-20T10:15:11.820Z","durationMs":95,"method":"GET","url":"https://api.example/v1/configurations/rst.crm","status":200,"requestHeaders":["accept","authorization"],"responseType":"application/json","responsePreview":"{\"Timeout\":30}"}
{"kind":"step","number":4,"title":"Ask the assistant through MCP","at":"2026-12-20T10:15:12.020Z"}
{"kind":"mcp","surface":"mcp","at":"2026-12-20T10:15:12.031Z","durationMs":420,"server":"2s","method":"tools/call","tool":"get_configuration","arguments":{"key":"rst.crm","form":"own"},"isError":false,"resultPreview":"{\"Timeout\":30}"}
{"kind":"end","outcome":"passed","at":"2026-12-20T10:15:12.600Z"}
```

| Kind | Fields | Meaning |
|---|---|---|
| `start` | `schema`, `test`, `project`, `attempt` | The first line |
| `mark` | `name` | A moment the core can find in the trace too (see [Clocks](#clocks)) |
| `step` | `number` (`null` for a step that is not in the case), `title` | The start of a step, which ends where the next one starts. As `Step(n, "…")` and `Step("…")` are today |
| `because` | `text` | The sentence for the next verification (`Because("…")`) |
| `verification` | `surface`, `text`, `passed`, `expected`, `actual`, `error`, `durationMs` | A check outside the browser, such as an assertion on a command's result (`SformResult`'s today) |
| `command` | `surface` (`terminal`), `commandLine`, `cwd`, `variables` (names only), `exitCode`, `durationMs`, `lines` (`atMs`, `stream`: `out`, `err` or `tty`, `text`), `input` (`atMs`, `text`) | A finished run of a command-line tool, as `TerminalRun` and `TerminalLine` are today. It is written when the command ends, with `at` its start |
| `http` | `method`, `url`, `status`, `durationMs`, `requestHeaders` (names only), `responseType`, `responsePreview` | An HTTP call that the test made itself. The preview is cut to a limit and redacted |
| `mcp` | `server`, `method`, `tool`, `arguments`, `isError`, `durationMs`, `resultPreview` | An MCP call. The arguments and the preview are redacted, and the preview is cut to a limit |
| `note` | `level`, `text` | A line of the test's own log |
| `attachment` | `name`, `path`, `mediaType` | A file the test wrote, such as an export |
| `end` | `outcome` | The last line. Without it, the core knows that the attempt stopped before its end |

**What the core makes of the log:**
- A `command` becomes the terminal's recording, `recording.cast` and its video, as the terminal recorder makes it today.
- `http` and `mcp` become timeline events with a caption each, for example "GET /v1/configurations/rst.crm → 200".
- With the trace's calls, everything lands on one timeline, and a journey becomes one story across its surfaces.

**Today in .NET.** The kinds `http` and `mcp` exist since Phase 6, as observations of the output model (`output.json`), not as events of a log. The client of `TestScope.CreateHttpClient` writes one per call into the step that is open when its answer is read: `http` with its name `<METHOD> <path>`, `status`, `contentType` (the media type alone) and `body` (JSON as JSON, other text as text, over 1 MiB only its length, `bytes`), and `mcp` for a JSON-RPC request in a POST, named by its method and tool (`tools/call list_projects`), with `status` and `result` or `rpcError`. It never keeps the value of a header but the answer's content type, the query, the user info of an address, or the body and the arguments of a request (of a JSON-RPC request, only its method and tool, in the name), and it has no duration and no preview: the body is the whole answer up to the limit, redacted, normalized and cut as every other observation. A timeline event of a call waits for this contract ([the reference](readme.md#observations)).

### Clocks

`at` is the test process's wall clock. The trace carries its own clock (its `wallTime` and `monotonicTime`, which `TraceReader` reads). The two agree when the browser runs on the test's machine. A remote browser, such as one on BrowserStack, may have a clock of its own. So the package writes a `mark` right after a call that the trace records too: `screencast-start`, after `page.screencast.start` returns. The core then shifts the log by the difference between the mark and that call's end in the trace.

### Redaction

- **In the package.** It redacts every value it writes:
  - the values of the environment variables that the manifest's `redaction.environment` names;
  - the values that the test registers as secrets (today's `AddSecret`);
  - the fields of a password.
- **In the core.** It redacts again, with the same values and the manifest's `patterns`, over the trace, the log and everything it builds, before anything leaves the CI.
- **What the files never hold:** the values of headers, the bodies of HTTP calls beyond the cut preview, and the values of environment variables. They hold the names only.

## What changes downstream

- **`timeline.json`** needs:
  - a `surface` on each event (`page`, `terminal`, `http`, `mcp`);
  - a test's `id` and `key` beside its class and method;
  - a recording of more than one medium: a page's video and a terminal's video, or one video composed of both.

  This is its version 2.
- **The input and output models** are in the recording set today, as `.input.json` and `.output.json`, written before the video, which stays last (`RecordingSetFiles`). The output diff of `Record-Tests.ps1` and of the CLI workflow compares a run's outputs with those of the newest set on the branch's history: the cheapest comparison of all, text without a video decoder, in any language. What changes: a run that is not recorded publishes them too. Today it keeps them only in its artifacts, as `Output:Keep` says, and a published set is never extended, so the sets made before them have none.
- **The recording sets** of a test without a case: `test-<key>-…` in `_tests/<key>/` ([the test identity](#1-the-test-identity)). The player and its helper read both kinds.
- **The player's links** of a test without a case, beside the spike's `#<project>/<case>/…`.

## Checking the contract

- **JSON Schemas** (2020-12) of the three files, kept with conformance vectors: a manifest, a trace and a log, with the timeline, captions and review the core must make of them.
- **A sample project per package** in CI, whose files are checked against the schemas and whose recording set is checked against the vectors' rules.
- **The .NET suites** can write the same files and compare their in-process recordings with the core's. That would show that the lifted core and today's code agree.

## Open questions

- **Renames.** How a renamed test keeps its history: a hint in the code (an earlier `id`), or a match of the source hash within a pull request.
- **Variants of one case recorded on one day**: closed by [The Plan of a Run](specs/2026-12-21%20The%20Plan%20of%20a%20Run.md#8-the-variant-in-the-name-of-a-recording-set-abstractions) (Phase 4): a variant's set has the variant after the commit, `case-<id>-<yyyyMMdd>-<commit7>-<variant>`, and older names read as before. The rows of `[Arguments]`, a `[Repeat]`, two tests that link one case and one test on two layouts still share a set; the test's `key` would separate them.
- **Plain videos.** Aligning a `recordVideo` video with its trace.
- **Previews of HTTP and MCP calls.** Their size limit, and which content types are shown at all. The output model of .NET keeps a body of JSON or text up to 1 MiB and nothing of another type; a timeline caption needs a shorter preview.
- **The schema names.** Whether `timeline.json` keeps its name `42.ui-automation.timeline.v1` or becomes `tholistic.timeline.v2` with the others.
