# Input Models, the Rebase and the Grok Review

Linear: [424-566](https://linear.app/424fun/issue/424-566/give-every-admin-ui-automation-test-a-defined-input-model), pull request [#301](https://github.com/akobr/mono.me/pull/301).

## Overview

This review continues [Input Models, the Merge of Main and the Review Findings](2026-12-29%20Input%20Models,%20the%20Merge%20of%20Main%20and%20the%20Review%20Findings.md) under the same [spec](../2026-12-28%20Input%20Models%20of%20the%20Admin%20UI%20Tests.md). The branch is rebased onto `main` (`a38f1eeb6`), and every point of the review by the Grok bot is checked against the code, tried to be refuted, and fixed where it holds. CodeRabbit left nothing to resolve: it skipped the pull request, because its 326 files are more than the 300 it takes.

## What Was Done

### 1. The rebase

The merge commit of 2026-12-29 is gone. Its resolutions are part of the commits of their areas now, and the first rebase gave the same tree as the merged branch, byte for byte. `main` then moved on by the comparison of two recordings (424-490). `CLAUDE.md`, `docs/github/workflows.md` and chapter 9 of the guide had conflicts, all within long lines. Both sides are kept in each.

### 2. A cleanup deletes only what its run generated (important 1)

The point holds, and organizations were worse than the review says. A test takes the name of its disposable project from its model, and the helper registered the deletion before the create. A fixed name in a JSON file would have deleted and purged a real project with that name. With the name of an organization that the user owns already, the create even succeeds: it adds a project there, and the cleanup then purges the whole organization.

`DisposableTargets.ThrowIfNotOfRun` refuses a key that does not start with the slug of the run. `DeleteDisposableTargetAtCleanup` calls it, also on the mock. The organization's helper and the tests of cases 5 and 8 registered the deletion after their create; they do it before now, as the project's helper did, so a refused name creates nothing. `DisposableTargetsTests` covers the guard.

### 3. A record states what its test relies on (important 2)

The point is right, but its examples are the harmless ones: a `toDaysAgo` of 0 or 1024-bit keys fail at their own step. The search it asks for found worse. Many tests **passed** with another value and checked nothing: a new value equal to the old one, a description at the limit instead of over it, a filter that matches everything. An "invalid" name that is valid would have created a project that nothing cleans up.

- `ModelValue.Require(value, holds, "must …")` in a record's property states such a rule. A wrong value fails every run at the model, also the target-free check, with the file, the variant and the rule. 48 records have 82 rules. `ModelValueTests` has at least one refused value for each.
- A value that fails at its own step with a clear message has no rule. The JSON files say in a comment what such a value stands for.
- `PlaceholderNamesTests` reports a placeholder that its test does not set, for example a misspelled one, and a key or an e-mail address without a placeholder, which every run would share.
- CFG-BND-01 (214) checks also that Effective does not show the evaluated value. Before, the test passed when it did.

Not done: the kind of a machine and the level of a secret stay in the models, because a wrong one fails loudly. Titles of steps stay fixed texts, as the guide asks.

### 4. The exceptions (important 3)

Partly right. Cases 11 and 40 make up an address (an unknown tab, an unknown type), so both have a model now: **216 models and 40 exceptions**. The other examples of the review follow the rule: the routing tests open addresses the product defines, and the tests on the mock's own data make up nothing. The reasons of cases 106, 136 and 497 did not say what their tests do and are corrected. The guide has the question that decides a doubtful case: what would a second variant of the test change?

### 5. The nits

| Nit | Result |
|---|---|
| `[NoInputModel]` in shared or qualified brackets changes the hashes | Fixed in `SourceDeclarations`, with tests |
| Rows without a `DisplayName` are skipped | No gap: the check of 2026-12-29 compares every row with its variant |
| A model file that does not parse hides the tests of its class | The check says so in one line |
| `test-cases.md` can drift from the code | `CaseListTests` compares the test, the variant and the reason of each case |
| Removed members of `UI.Admin.Automation` | Nothing in the repository uses them, and the project is not packable |
| Names with a variant | Break nothing: Testiny goes by the id of the case, a recording by the case and the variant |
| A helper for the three lines at the start of a test | Not done: the lines are plain, and the guide teaches them |

### 6. Validation

- `Checks` 206 of 206, `Narration` 81 of 81, `ChromiumChecks` 32 of 32, the checks of the journeys 53 of 53.
- All ten areas ran on the mock on both layouts after the rebase: 490 passed, 21 were skipped by their layout, and one failed. Case 173 leaves the page while an import runs, and the mock's import takes two seconds. On the busy computer the import ended before the test had left the page, so no toast came, as the comment of the test says. It passed in three repeats. The test does the same on `main`.
- **An independent review** of the two commits with the fixes found six gaps in the new rules and checks, all without an effect on today's models. They are closed in a third commit: each invalid key of case 15 must have one fault only, a quoted name must stand before its address, the terms of the filter must have their qualifier, the unknown tab must not be a tab, and `PlaceholderNamesTests` reports a test that never calls `Fill`. A comment on the cleanup of an organization is corrected. The changed classes passed on both layouts again.

### 7. Recordings

`Record-Tests.ps1 -Base fdb08b8bb -DirectOnly` recorded the five tests whose own code or model changed (5, 8, 11, 40, 214). All passed at `e3b246344` and are published to their Testiny cases. 92 more tests only reach the guard or a rule, which change nothing on the screen; their recordings stay until the workflow `Platform.UI.Admin.Recordings` runs after the merge.

- **Output.** 214 and 8 are the same as before. 11 and 40 have no base under their new names. 5 has four changes, all from the admin UI of `main` since its last recording.
- **The QA reviews** list nine gaps in 5, 8, 11 and 40. Six of them, in 11 and 40, are about the query of an address, for example "opened /monitor without tab=summary". The tests open and check these queries (`ExpectQueryAsync`), but a recording shows an address without its query, so the reviewer cannot see it. The steps and their checks are not from this change.
