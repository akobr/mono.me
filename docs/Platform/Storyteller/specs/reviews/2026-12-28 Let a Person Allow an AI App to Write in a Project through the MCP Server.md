# Let a Person Allow an AI App to Write in a Project through the MCP Server (424-335)

Date: 2026-12-28

## Overview

All five phases of [2026-12-28 Let a Person Allow an AI App to Write in a Project through the MCP Server](../2026-12-28%20Let%20a%20Person%20Allow%20an%20AI%20App%20to%20Write%20in%20a%20Project%20through%20the%20MCP%20Server.md) are done. A person can let one client app of the MCP server write in one project for 1 hour to 7 days. The app asks and gets a code, the person approves the code in the admin UI, and takes the consent back there. The person's role still decides every write, and the app never gets a secret.

**Nothing changes in production with this pull request.** `prod.bicepparam` keeps `ReadOnly` and `NoSecretReveal`. The operator switches the feature on later with the runbook's section "Let people allow an app to write", after the API, the admin UI and the MCP server run a build with this change.

## What Was Done

### 1. The restriction and its check

- `ActorRestrictions.ReadOnlyWithoutConsent` with the start checks of the spec in `TokenExchangeOptionsValidator`, and a warning of `TokenExchangeActorNotice` when `ReadOnly` next to it makes it useless. `GET v1/auth/configuration` has `TokenExchange.WriteConsents`.
- `ActorRestrictionMiddleware` reads the consent for the exact account, actor, client and project of the route, without a cache, and runs the handler in `WriteConsentScope`. `WriteConsentOperations.All` is the closed list of the 21 functions a consent covers.
- `ActorRefusedOperations` is now a map from the function to its message. The lookup, the approval and the revoke of a consent joined it.
- **Deviation:** the order in the middleware is refused operations, `ReadOnly`, a missing client id, the ask, the list. A token without a client id gets `ActorReadOnly` for the ask too. The spec said `ActorRestricted` in section 3 and `ActorReadOnly` in section 5.

### 2. The limits inside an allowed write

`WriteConsentLimits` holds what no consent allows, and the services call it at each write.

- **No secret pair.** `GetSecretRightsAsync` withholds the write right.
- **No new binding.** The document to store is compared with the stored one, place by place. This covers set, patch, create and restore of configurations and templates. The `Values` of an annotation are compared the same way, so a binding that was there may stay; the spec refused any. The value of a public pair may not start with `@`.
- **No reference to a secret of a vault** and **no stored directive**. Both came from the review of the change, see section 7.
- **No re-creation** of a deleted annotation (`409 AnnotationDeleted`).
- A restore of a deleted configuration that has bindings is refused, because nothing is stored to compare it with. The person restores it.
- A bulk create works key by key, as before. The annotations before a refused one stay created.

### 3. The store and the audit

- `CosmosWriteConsentService` keeps the requests (`wcr.`) and the consents (`wcn.`) in `core`, partition `access`. Approving is one batch: the request is deleted, the consent and the audit record are written. A consent is tied to the project's `Instance` and creation time.
- The purge of a project or an organization removes both kinds. The purge of a view doesn't.
- `AccessAuditAction` has `WriteConsentGiven` and `WriteConsentRevoked`, and `AccessAuditTargetKind` has `ClientApp`. An API build from before this change can't read such records, so its access audit fails for the organizations that have them. The runbook says it next to the rollback.

### 4. The API and the SDKs

- Five routes in `V1/WriteConsentsHttp.cs`: ask, list, revoke, look up, approve. Error codes `WriteConsentRequired`, `WriteConsentNotEnough` and `WriteConsentRequestNotFound`.
- The OpenAPI document `0.10.105` and both SDKs are generated from the build of this branch.
- The `403` of each function of the list says in the OpenAPI document that an app may need a consent.

### 5. The MCP server

- `request_write_access` answers the code, its end and the link to the admin UI, and tells the assistant that only the person opens the link and allows it. While a consent holds, it says until when.
- Under the new restriction the server lists the read tools, the 17 write tools a consent can cover and `request_write_access`. Every other write tool is hidden and refused before it runs.
- `Mcp:AdminUiUrl` is optional. Without it the tool names the page and gives the code alone.
- A test compares the list of tools with `WriteConsentOperations` of the API, and checks that the page of the link exists in the admin UI.

### 6. The admin UI, the deployment and the docs

- **Admin UI.** The page `/account/ai-apps` shows the app's id, the project with the person's role, the code to compare, what the app may and may not do, and the choice of the time. The card "AI apps" on the account page lists the consents with **Revoke**. Where the deployment offers no consents, the card is hidden and the page says so. The histories and the versions name the app of a write ("via mcp"). A unit test compares what the page says an app may do with `WriteConsentOperations` of the API, and `Platform.UI.Admin.yml` runs when that file changes. What the page says an app may not do has no such test: a change of `WriteConsentLimits` needs a look at `app/utils/ai-apps.ts`.
- **Deployment.** `main.bicep` accepts the new value and fails it together with `authKitCustomDomain`. The MCP server gets `Mcp__AdminUiUrl`. It has no rule for `NoSecretReveal`: the actor's own default adds it, whatever the list says.
- **Docs.** All documents of the spec's section 11, and `key-values.md`. Five documents said that no client is trusted in production; they now name the claude.ai connector, which is trusted since `eea184cfb`. The texts of 42for.net about the feature go with the switch, and the runbook lists them.

### 7. What the review of the change found

Three reviewers looked for a bypass, for mistakes in the backend, and for mistakes in the MCP server, the templates and the docs. A fourth one tried to refute their findings. Two were real, both in the limits:

- **A reference to a vault's secret passed as plain text.** The limit looked only at the content type that the app itself declares. But an application that uses the .NET provider with a secret resolver judges the text alone, so `kv://prod-vault/db-password` in a public pair or in a configuration would have made it read that secret with its own rights and put it under a harmless name. `SecretReferences.LooksLikeReference` now tells a reference by its text, wider than the provider does, and a new one is refused in pairs, configurations, templates and `Values`.
- **A stored directive ran later for somebody else.** An app could store a `$patch` or a `$remove` at the root of a document. The next merge write of the person, `sform` or a machine would have run it, outside every limit and under their name. A document with a new root directive is now refused.

One case stays open and is documented in `access.md`: a new `@public(key)` can point to a public pair in which a person stored a reference. `AllowedVaults` of the provider limits it, and the spec accepts a comparable risk ("A configuration decides where a secret goes").

Two smaller fixes came from the tests: the lookup and the approval answer `400` for a missing body, as every route with a JSON body does (it was `404`), and a wrong name in the body of the ask is no longer described as one of the route.

A separate review of the admin UI, with 23 temporary faults put into the code to see whether a test notices, found and fixed among others:

- With a browser clock that runs ahead, the account card hid an app that could still write, so nobody could revoke it there.
- The list of what an app may not do didn't name references to secrets.
- After a refusal, a failed lookup or a cancelled sign-in, the page dropped the keyboard focus, and one refused approval ended without a message.
- No test noticed when "via mcp" was missing in the annotation detail, the templates or the key/value conflict (now `via-app.test.ts`).

A last review of the whole branch found seven smaller defects, all fixed:

- When the connection broke during an approval, the page said that the app was not allowed to write, although the consent could already hold. It now says that the app may be allowed already.
- A failed load of the account looked like a missing role, and the chosen time went back to 1 day after a lost connection.
- Where a deployment offers no consents, the page said that untrusted apps only read. That is true in production, but not in a deployment without any restriction.
- The hand-written methods of the C# SDK that keep the ETag had the old texts of the errors. `Sdk.NSwag/test` compares them, and it had not been run before.
- A command in the README of the TypeScript SDK named the older OpenAPI document.
- `Platform.Storyteller.Mcp.yml` didn't run when a file changed that the MCP server's tests compare it with.

CodeRabbit's review of the [pull request](https://github.com/akobr/mono.me/pull/303) had six minor findings, all valid and fixed:

- `WriteConsents` of `GET v1/auth/configuration` looked only at the clients an actor doesn't trust. An actor can also ask its trusted clients for a consent and let the others only read. `TokenExchangeActorOptions.OffersWriteConsents` now decides it for the flag and for the warning at the start.
- A refusal that came after the person had opened another request blocked that other request on the approval page.
- Four texts of the docs: a revoke can reach another instance of the API a moment later (Session consistency), `@public(key)` is the one new binding that is allowed (two places), and the approval needs a recent sign-in only while the step-up is on.

### 8. Checks

Run on this branch, on a developer machine. All checks of the pull request passed too, with the whole Cosmos DB suites on the vNext emulator, the tests that need the classic one, and the visual suite of the admin UI.

| Check | Result |
|---|---|
| Build of `42.mono.slnx` | 0 errors |
| `Backend.Core/test` | 1948 passed |
| `Api.Functions/test`, Release | 9161 passed, 1 skipped |
| `Api.Functions/test`, Debug | 9161 passed, 1 failed: `Responsibilities_NameQuery_IsNoLongerAServerError("^inv")` ran into the time limit of a regular expression on the busy machine. Its class passes alone (243 tests), and this change doesn't touch its code |
| `Backend.CosmosDb/test`, the classes this change touches, on the vNext emulator | 337 passed, 5 skipped (they need the classic emulator) |
| `Mcp/test`, `Sdk.NSwag/test` | 935 and 610 passed |
| `Cli/test`, `Access.Federation/test`, `DbCreator/test` | 2955, 540 and 229 passed |
| The other unit tests of the platform that need no container (25 projects) | 7243 passed, 3 skipped |
| The automation suites without a target: `Coverage`, `Checks`, `Narration` | 12, 43 and 79 passed |
| The automation suite of the admin UI on the mock: Elementary, sign-in, preferences, navigation | 52 passed, 1 skipped |
| TypeScript SDK: type check, lint, tests | clean, 529 passed, 1 skipped |
| Admin UI: build, lint, unit tests | clean, 3655 passed (3656 with the last test of the page) |
| Admin UI: Playwright on the mock, desktop and mobile | 654 passed, 30 skipped. After the last three fixes of the page only its spec, the access audit and the accessibility specs ran again |
| Bicep: `build` of the four entry points, `build-params` | exit 0; `bicep snapshot` shows that the new value fails together with `authKitCustomDomain` |

The Playwright suite of the exhibition's page, which this change doesn't touch, failed twice on the pull request: axe measured the labels of two tabs on a phone 45 to 80 ms after a click, while their color still changed. `expectAccessible` of that suite now waits for the running animations that end, as the one of the admin UI does. On a developer machine 2 of 32 runs of the two tests failed before and none after, and the whole suite passed (394 passed, 2 skipped).

### 9. What was not checked

- **No real sign-in and no real AI app.** Nothing ran against AuthKit, claude.ai or production. The runbook's table of checks after the switch covers it, and `development.md` has the steps for a local run with a real client.
- **No screenshot of the account page** is in the visual suite of the admin UI.
- **No automated test against a deployed target** for the page and the card: only an app that is connected through the MCP server makes a request. Their seven cases in Testiny (ACC-AIA-01 to ACC-AIA-07, 586 to 592) and the tests of them run on the mock ([2026-12-29 Test Cases of the AI Apps Page and Their Automation](../../../UI.Admin.AutomationTests/specs/2026-12-29%20Test%20Cases%20of%20the%20AI%20Apps%20Page%20and%20Their%20Automation.md)).

### 10. Known limits

- A new `@public(key)` can point to a stored reference (section 7).
- An ask that races an approval can leave a request that waits for up to 15 minutes. It gives nothing by itself.
- An ask, an approval or a revoke that loses three races in a row on the same document answers `500`. Nothing is changed then, and repeating it helps.
- The code of a link goes through the sign-in as part of the return address when the person is signed out. It works only for the account it was made for, and only on the approval page.
- [424-313](https://linear.app/424fun/issue/424-313) stays open. The start check of the spec's D8 keeps the feature out of a deployment where its gap matters.

### 11. Rollout

The runbook's section "Let people allow an app to write" has the commands and the checks.

1. The workflows deploy the API, then the admin UI and the MCP server, each after its approval. Nothing changes for the apps.
2. The operator puts `ReadOnlyWithoutConsent` in place of `ReadOnly` in `prod.bicepparam` and runs `main.bicep`.
3. The texts of 42for.net follow.

Before a rollback of the API to a build from before this change, set the value back and run `main.bicep`: the older build doesn't know the restriction.
