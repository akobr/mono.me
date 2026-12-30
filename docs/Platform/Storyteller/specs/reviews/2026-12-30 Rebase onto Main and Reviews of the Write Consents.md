# Rebase onto Main and Reviews of the Write Consents (424-335)

## Overview

The branch of [2026-12-28 Let a Person Allow an AI App to Write in a Project through the MCP Server.md](<../2026-12-28 Let a Person Allow an AI App to Write in a Project through the MCP Server.md>) was rebased onto `main` twice: at `b5fdd5f72`, 65 commits after its old base, and at `1bccae752`, 27 commits later. Three changes of `main` meet it: the features by deployment, plan and project (424-458), the list of the API functions that a machine may call (424-58), and the input models of the admin UI tests (424-566). Then the open findings of the reviews of pull request #303 were checked on the rebased code: two of CodeRabbit, and five findings with some smaller remarks of Grok, whose review was made at `235eb59`.

The first review of the branch is [2026-12-28 Let a Person Allow an AI App to Write in a Project through the MCP Server.md](<2026-12-28 Let a Person Allow an AI App to Write in a Project through the MCP Server.md>).

## What Was Done

### 1. The conflicts

- **The access audit** has the actions of both sides, `OrganizationTypeChanged` of `main` and then `WriteConsentGiven` and `WriteConsentRevoked`. The API document listed them in another order than the enum. The API's own test found it.
- **The functions open to machines.** `main` refuses a machine every function that isn't marked `[MachineAllowed]`, and its tests want exactly one mark on each function. The five functions of `WriteConsentsHttp` are marked `[UserOnly]`; the branch's lines in the old list of `OperationAccess` are gone with that list. A machine is refused before the restrictions of actors are asked, so the consents change nothing for machines. A comment on pull request #303 lists what the merge with 424-58 needs: the marks, the sides to take in four files, the order of the middlewares and the test tables. Each point was checked against the branch after the second rebase, and all of them were already met.
- **The MCP server** explains the refusals of both sides (`ApiErrors.cs`): a feature that isn't offered or not in the plan, and a write without a consent.
- **OpenAPI and the SDKs.** The document is `0.10.115`, exported from the rebased API, and both SDKs are generated from it. The branch's own `0.10.105` is gone.
- **`CLAUDE.md` and the docs** (`access.md`, `access-audit.md`, `authentication.md`, `mcp.md`) have the statements of both sides.
- **The admin UI tests** need an input model or a reason for having none since 424-566. Three of the seven tests of the page "AI apps" have a model now, and four a reason. The [review of the tests](<../../../UI.Admin.AutomationTests/specs/reviews/2026-12-29 Test Cases of the AI Apps Page.md>) explains the choice (section 6).

`main`'s new write route next to these changes, `PUT v1/access/points/{key}/type`, stays refused under a consent, because the list of what a consent allows is closed. `access.md` names it now among the things that no consent allows.

### 2. The CodeRabbit review

- **The flag `WriteConsents` ignores trusted clients.** It was fixed before the rebase and still is (`df9930db1`): `TokenExchangeActorOptions.OffersWriteConsents()` decides for the flag and for the notice at the start.
- **The description of `ApproveWriteConsent` forbids every new binding.** Valid: a consent allows `@public(key)`. The description of the error `ForbiddenActorNeedsConsent` and the hand-written part of the C# SDK said the same. All three are corrected, and the document and the SDKs are generated again.

### 3. The Grok review

Two findings led to a change of the code:

- **A binding inside a Newtonsoft token isn't found** (1). `WriteConsentLimits` turns a value into JSON before it looks for bindings and references. `System.Text.Json` wrote a nested `JToken` as empty arrays, so the check would have seen nothing. A failing test proved it. No request reaches it today, because the API and the store hold `JsonElement`s, but a check of the limits must not depend on that. A converter writes such a token as it is now.
- **Two waiting requests can have the same code** (4). The chance is about one in a billion, but a person could then have allowed the wrong app. A code that finds more than one request finds none now, so the answer is `404` and the app asks again.

The others change no behavior:

- **Schemas aren't checked** (2). Nothing in a schema becomes a value of a configuration: the check of a configuration works on a copy, and a `default` is never written back. A comment, a sentence in `access.md` and a Cosmos DB test say so now.
- **A code can be renewed without an end** (3). That is intended. The same person, app and project get the same code again, so the link that the person already has keeps working, and it finds nothing that wasn't asked. `access.md` explains it.
- **Two more reads per write** (5). They cost about 3 RU, only for apps under the restriction, and they are read fresh on purpose: a revoke counts from the next request.
- **The page doesn't say that a consent covers every view.** It does, on the page where the person allows it.
- **A rollback of the API needs `ReadOnly` first.** The runbook and the first review have it.
- **The code is in the address, and so in logs.** It is no secret. It works only for the account that the app acts for.
- **A plain address with `/secrets/` can be refused.** That is the safe side of the check, and it needs an address that looks like one of a vault: `https://example.com/docs/secrets/intro` passes.
- **Consents of a deleted account stay for up to 7 days.** Nobody can get a token for them, and they expire on their own.
- **`ActorRestrictionMiddleware.Invoke` is hard to read.** It returns early now.

### 4. Tests

New are `UnderAConsent_ABindingInsideAValue_IsFoundWhateverHoldsIt`, `ACodeThatTwoRequestsHave_FindsNone_AndAllowsNone` and `ABindingInASchema_NeverBecomesAValueOfAConfiguration`.

### 5. The recordings

The rebases replaced the commits of the recordings, and the second one changed the tests, so the seven tests of the page "AI apps" (TC-586 to TC-592 of `2SP`) were recorded again, from `68de606`. All passed and are published to their cases. Four QA reviews say covered, and the other three name five gaps, which the [review of the tests](<../../../UI.Admin.AutomationTests/specs/reviews/2026-12-29 Test Cases of the AI Apps Page.md>) explains.

## Verification

Passed on the second base (`1bccae752`):

- the target-free checks of the admin suite (`Checks` 218, `Narration` 81, `ChromiumChecks` 32) and of the journeys (53)
- the seven tests of the page "AI apps" on the mock
- 5254 unit tests of the API: the marks of the functions, the API document, the routes of tenants, deleted targets, the restrictions of actors and the write consents

The second rebase changed no file of the API, the SDKs, the MCP server or the admin UI, so the results on the first base (`b5fdd5f72`) still count for them:

- the unit tests of the API (9688) and Mcp (956), and an export of the API document that differs from the committed `0.10.115` only in its version

Passed before the last eight commits of the first base (424-58) came in, which change only the API and documents:

- the unit tests of Backend.Core (2131), the federation (541), the C# SDK (616) and Cli (3012)
- on a Cosmos DB container (vNext): the store of the consents and their limits (29)
- the TypeScript SDK (533), and the admin UI's lint, type check and unit tests
- `bicep build` of `main` and `domains`

23 of the admin UI's 3799 unit tests ran into their time limit of 5 seconds on a busy machine. Their 10 files passed when they ran alone with a longer limit.

Left to the checks of the pull request: the whole Cosmos DB suites on both emulators, the tests of DbCreator and the admin UI's Playwright suite.

Not verified: **nothing ran against a real AuthKit sign-in, a real AI app or a deployment**, as before.
