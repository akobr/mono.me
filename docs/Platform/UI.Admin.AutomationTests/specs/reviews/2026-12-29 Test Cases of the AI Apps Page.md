# Test Cases of the AI Apps Page

## Overview

This review covers the whole of [the plan of 2026-12-29](../2026-12-29%20Test%20Cases%20of%20the%20AI%20Apps%20Page%20and%20Their%20Automation.md), done in one phase on the pull request of [424-335](https://linear.app/424fun/issue/424-335/let-a-person-allow-an-ai-app-to-write-in-a-project-through-the-mcp) ([#303](https://github.com/akobr/mono.me/pull/303)). The page `/account/ai-apps` and the card "AI apps" of the Account page have seven functional cases in Testiny project `2SP` and one narrated test per case. All seven run on the mock only.

## What Was Done

### 1. The cases

- **Testiny.** The new folder **AI Apps** (131) under **Access** (11) has the cases 586 to 592 (ACC-AIA-01 to ACC-AIA-07), with the layout of their neighbours: reference, role and mode, the setup, the test. They were created through Testiny's MCP server, in its `xml` format: in `markdown` a text such as `<date and time>` could be read as an HTML tag and dropped.
- **The snapshot** `Narration/case-steps.json` was read again with `CaseStepsSnapshotUpdate`. Besides the date it differs only in these seven cases.
- **An independent review came first**, because a case can't be deleted through that server. It compared each step with the product's code and with the assertions of its test. What it corrected in the cases:
  - The record 'Write consent revoked' has the Change 'until &lt;date and time&gt; → none', not only the time.
  - acme.billing has three members, so Grace Hopper is "a Contributor there" and not "the other member".
  - The calls to the mock's API are written out, so that a person can do the steps by hand, and "no approval" names its request.
  - A second code replaces the text of the field.

### 2. Page objects, routes and mock calls

As planned: `AiAppsPage`, `StepUpDialog`, `OrganizationAuditPage`, the card in `AccountPage.ACC.cs`, `AppRoutes.AiApps(code)` and `OrganizationAudit`, and three calls of `MockApi`. No locator for the empty card, because every case keeps the app that may write in acme.shipping.

The same review found promises without a check in their own step, which a recording's QA review reports as a gap. The tests now check:

- 'Allow' in step 1 of ACC-AIA-01;
- the question after the deletion in ACC-AIA-07, and both of its dates;
- the address with the code in ACC-AIA-03, ACC-AIA-04 and ACC-AIA-05 with an assertion of its own (`ExpectAddressOfTheRequestAsync`), because a recording doesn't count the wait of `App.ExpectQueryAsync` as a check.

The QA review of a preview recording found three more: the whole Change of both audit records, the app's whole id in the tooltip of the Target, and the project's name on the card in ACC-AIA-04.

### 3. The recording profile

Four patterns, two more than the first draft. Two recordings of one commit had the same outputs after the first two, but a close look at the clock showed two more edges: in the first half second after Allow the end reads `in 8 hours` or `tomorrow`, and later `in 7 hours` or `in 23 hours`. Every recording so far shows the later text, some of them only 130 ms after the edge. The two patterns match only a snapshot's `- time: ` line.

### 4. Checks

| What | Result |
|---|---|
| `AiAppTests` on the mock: desktop, phone layout, and twice with the `recording` profile | 7 of 7 passed each time |
| The outputs of the two recordings | the same |
| `AiAppTests`, `SignInTests` and `MemberTests` on desktop | 31 passed |
| A copy of the UI with seven independent breaks, one per case (before the independent review) | all 7 tests failed, each for its break; with the original code all passed |
| Categories `Checks` and `Narration`, `ChromiumChecks` | 122 and 7 passed |
| `Checks` of the journeys, unit tests of `Automation.Shared` | 53 and 70 passed |

**The recordings.** `Record-Tests.ps1` selected exactly the seven new tests and published a recording of each to its case, first for commit `81b4912`. After the rebases onto `main` and the input models (section 6) it recorded them again, the last time for `68de606`. The older recordings, of `81b4912`, `a2ca54e` and `68644f3`, are still attached to the cases, but their commits are no longer on the branch. The QA review calls four cases covered (586, 587, 591 and 592) and names five gaps in the other three. They stay, because the tests check them with TUnit's assertions (section 5): no approval was sent (588 step 6, 589 steps 2 and 3), and the way through `/callback` (589 step 3, 590 step 2).

The first QA review named three more gaps in 587: the arrow of the Change, the exact `title` of the Target, and the check of the Account page. Nothing in the test changed since then, and the second review counts these steps as covered.

### 5. What is not covered

- **A deployed target.** Only an app that is connected through the MCP server makes a request, and no test has one.
- **"No request was sent" and the way through `/callback`** are checked in the tests with TUnit's assertions, because Playwright has none for them. A recording's QA review doesn't see such a check. It is the same in the cases of deleting (`DeletionTests`) and signing in (`SignInTests`).

### 6. The input models

`main` asks every admin UI test of a case for its data since 424-566: a JSON model, or a reason why it has none. The plan is older and has no word about it, so this was added on 2026-12-30, after the second rebase.

- **Three tests have a model** (`AiAppTests.json`): the chosen duration of ACC-AIA-01 and ACC-AIA-04 (`ConsentDurationModel`), and the four typed codes of ACC-AIA-03 (`TypedCodesModel`).
- **Four have `[NoInputModel]`** (ACC-AIA-02, ACC-AIA-05, ACC-AIA-06 and ACC-AIA-07). They only use the one request that waits in the mock. Its code, app and project belong to the mock, as the guide's "What is data" says, so they stay in the code for all seven.
- **Two rules** refuse a value with which a test would pass and check nothing: the duration must not be the one the page has chosen already, and the right code must be typed without the hyphens that the app shows. `ModelValueTests` has a refused value for each use.
- **The end on the Account page** follows from the duration, so ACC-AIA-01 and ACC-AIA-04 compute it (`EndOf`) and no longer repeat it as a text.
