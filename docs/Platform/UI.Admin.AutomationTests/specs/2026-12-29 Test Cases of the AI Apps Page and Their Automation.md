# Test Cases of the AI Apps Page and Their Automation

Linear: [424-335](https://linear.app/424fun/issue/424-335/let-a-person-allow-an-ai-app-to-write-in-a-project-through-the-mcp) · pull request [#303](https://github.com/akobr/mono.me/pull/303)

## Problem

The pull request of 424-335 adds two places to the admin UI: the page `/account/ai-apps`, where a person lets an AI app write in one project until a time they choose, and the card "AI apps" of the Account page, which lists these apps and revokes them. Neither has a functional test case in Testiny project `2SP`, nor a test in `UI.Admin.AutomationTests`. A consent gives an app the right to change what running systems read, so QA needs its flows as cases, each with a recording.

## Current State

- The page is `src/Platform/ui.admin/src/app/pages/account.ai-apps.vue`, the card `app/components/access/AiAppsCard.vue`, and their texts are in `app/utils/ai-apps.ts`.
- The Playwright suite of the UI (`src/Platform/ui.admin/src/test/e2e/ai-apps.spec.ts`) covers the flows against the mock. It stays the fast regression suite; the cases below are the functional ones for people, with narrated recordings.
- In the mock's `default` dataset one request waits under the code `482-915-037` for `acme.billing` and never ends, and another app may write in `acme.shipping` since 5 hours. Ada Lovelace is the Owner of `acme` and `acme.billing`.
- `UI.Admin.Automation` has no page object of this page, of the card, of the organization's audit (`/<org>/audit`) or of the dialog "Confirm it's you", and `MockApi` has no call for `window.storytellerMock.staleSignIn()`.
- The catalogue has 256 cases, 22 of them mock only (mode M).

## Proposed Changes

### 1. The cases

A new sub-folder **AI Apps** of the Testiny folder **Access**, for the class `AiAppTests` in `Tests/Access/AiAppTests.cs`, with the references ACC-AIA-01 to ACC-AIA-07. Every case has type Functional, status Ready for Test, automation Automated, role Any and mode M.

They are mock only because a request comes from an app that is connected through the MCP server and exchanged a person's token there, which no test of the admin UI has. A deployed target without the setting offers no consents at all.

##### ACC-AIA-01 A person lets an AI app write in a project for the time they choose
- **Priority** High · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_LinkOfAnApp_AllowedForTheChosenTime`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037; another app may write in acme.shipping. The user is Ada Lovelace, Owner of acme.billing.

1. Open /orgs, then the app's link /account/ai-apps?code=482-915-037 → 'Let an app write in acme.billing?' with the App 'https://assistant.example.com/.well-known/oauth-client/workspace-connector.json' as plain text (no link), the Project 'acme.billing' with 'Your role: Owner', and the Code '482-915-037'; 'How long may it write?' offers '1 hour', '8 hours', '1 day' and '7 days', with '1 day' chosen; 'Until <date and time>. You can revoke it on your account page at any time.'; "Don't allow" and 'Allow'
2. Choose '8 hours' → '8 hours' is chosen in place of '1 day', and the time after 'Until' changes
3. Click 'Allow' → toast 'The app may write in acme.billing'; the Account page (/account) opens, and its card 'AI apps' ('The apps you let write for you, each in one project.') lists two apps: acme.billing with the app's id and 'Allowed <when> · ends in 7 hours' (or 8), and acme.shipping
4. Go back in the browser → the Organizations page with acme, not the page with the code

##### ACC-AIA-02 Revoke ends the write access of an AI app, and the audit of the organization keeps both
- **Priority** High · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_Revoke_EndsTheAccessAndIsAudited`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037; another app may write in acme.shipping. The user is Ada Lovelace, Owner of acme, who may read the organization's audit.

1. Open the app's link /account/ai-apps?code=482-915-037 and click 'Allow' → the Account page opens, and its card 'AI apps' lists acme.billing
2. Click 'Revoke' of acme.billing, then 'Cancel' → the dialog 'Revoke write access to acme.billing?' says 'The next change of this app is refused. It can still read, and it can ask you again.' and names the app's id; after 'Cancel' the card still lists acme.billing
3. Click 'Revoke' of acme.billing again and confirm with 'Revoke' → toast 'Write access revoked'; the card no longer lists acme.billing, and still lists acme.shipping
4. Open /acme/audit → one record 'Write consent given' with the Change 'until <date and time>', and one 'Write consent revoked' with the Change 'until <date and time> → none'; each with the Project 'billing', the app's id as the Target (cut in the cell, whole in its tooltip) and the Actor 'Ada Lovelace'
5. Open the app's link again → 'No request waits with this code' with "You're signed in as ada@example.com.", because a code works once; no 'Allow'

##### ACC-AIA-03 A code can be typed, a wrong one is refused with the reason, and Don't allow sends nothing
- **Priority** Medium · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_TypedCode_IsCheckedAndCanBeRefused`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037; another app may write in acme.shipping.

1. Open /account/ai-apps → the heading 'AI apps', the field 'Code' with the focus, and 'Continue'
2. Type 'BCDF-GHJK' and press Enter → under the field 'This code has only digits, such as 482-915-037. One with letters signs in a device, which gives full access.'
3. Replace the text with '482-915' and press Enter → under the field 'The code has nine digits, such as 482-915-037.'
4. Replace the text with '111-222-333' and press Enter → 'No request waits with this code'; no error under the field, which has the focus
5. Replace the text with '482 915 037' and press Enter → 'Let an app write in acme.billing?', which has the focus; the address has code=482-915-037
6. Click "Don't allow" → the Account page opens, and its card 'AI apps' lists acme.shipping and not acme.billing; the page sent no approval (no POST …/access/write-consents/approve)
7. Open the app's link /account/ai-apps?code=482-915-037 → the request still waits: 'Let an app write in acme.billing?' with 'Allow'

##### ACC-AIA-04 Letting an app write needs a recent sign-in, and the chosen time survives it
- **Priority** Medium · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_StaleSignIn_IsConfirmedFirst`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037. The last sign-in is older than 10 minutes: window.storytellerMock.staleSignIn() once the page is open.

1. Open the app's link /account/ai-apps?code=482-915-037 with a sign-in that is not recent, choose '7 days' and click 'Allow' → the dialog "Confirm it's you"
2. Click 'Cancel' → the dialog closes; 'Allow' has the focus, '7 days' is still chosen, and the page sent no approval (no POST …/access/write-consents/approve)
3. Click 'Allow' again, then 'Sign in again' → the sign-in passes /callback and comes back to the same request with the toast 'You signed in again'; '7 days' is still chosen, and the page sent no approval by itself (no POST …/access/write-consents/approve)
4. Click 'Allow' → the Account page opens, and its card 'AI apps' lists acme.billing, which ends 'next week' (or 'in 6 days')

##### ACC-AIA-05 A signed-out person opens an app's link and comes back to the request after the sign-in
- **Priority** Medium · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_SignedOutLink_ReturnsToTheRequest`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037.

1. Open /orgs, then the user menu and 'Sign out' → /login with 'Continue with AuthKit'
2. Open the app's link /account/ai-apps?code=482-915-037 → the sign-in passes /callback and returns to the link with its code: 'Let an app write in acme.billing?' with the Code '482-915-037', '1 day' chosen, and 'Allow'

##### ACC-AIA-06 A person who may not write in the project can't let an app write there
- **Priority** Medium · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_RoleTooLow_CannotAllow`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037; another app may write in acme.shipping. The user is Ada Lovelace, the only Owner of acme.billing; Grace Hopper (user_01MOCKGRACE) is a Contributor there.

1. Open the app's link /account/ai-apps?code=482-915-037, and let another Owner take you out of acme.billing meanwhile (in-page calls to the mock's API: PUT v1/access/points/acme.billing/members/user_01MOCKGRACE with {"Role":"Owner"}, then DELETE v1/access/points/acme.billing/members/user_01MOCKADA) → the open page still offers 'Allow'
2. Click 'Allow' → 'You need the Contributor role in acme.billing' in place of the durations; no 'Allow', only "Don't allow"
3. Reload the page → the same at once: 'You need the Contributor role in acme.billing', no durations and no 'Allow'
4. Click "Don't allow" → the Account page opens, and its card 'AI apps' lists acme.shipping and not acme.billing

##### ACC-AIA-07 No app is let to write in a deleted project, and the page says why
- **Priority** Medium · **Role** Any · **Mode** M · **Test** `AiAppTests.AiApps_DeletedProject_IsRefusedWithTheReason`
- **Preconditions** Mock, default scenario. An AI app asked to write in acme.billing and shows the code 482-915-037; another app may write in acme.shipping.

1. Open the app's link /account/ai-apps?code=482-915-037, and let somebody delete the project acme.billing meanwhile (an in-page call to the mock's API: DELETE v1/access/points/acme.billing?confirm=acme.billing) → the open page still asks 'Let an app write in acme.billing?'
2. Click 'Allow' → 'The app was not allowed to write' with "The project 'acme.billing' was deleted on <date and time>; it is restorable until <date and time>."; the page stays, and 'Allow' has the focus
3. Open /account → the card 'AI apps' lists acme.shipping and not acme.billing

**Not automated here:**

- the time a request waits (15 minutes) and the end of a consent: the mock's request never ends, and the unit tests of the API and of `app/utils/ai-apps.ts` cover both;
- the app's own side, that its next change is accepted, and refused after Revoke: the tests of the MCP server and of the API cover it;
- the longest client id on every screen, a change of the request while an answer is under way, and failures of the network: the UI's own suites cover them;
- the page on a platform that offers no consents: the mock's authentication settings always offer them.

### 2. Page objects, routes and mock calls (`src/Platform/UI.Admin.Automation/src`)

- `Pages/AiAppsPage.cs`: both states of the page, the request (`Question`, `ClientId`, `Project`, `Code`, `Duration`, `End`, `AllowButton`, `RefuseLink`, the alerts) and the field of the code (`CodeField`, `CodeError`, `NoRequestAlert`), with `OpenRequestAsync`, `OpenAsync`, `EnterCodeAsync` and `ChooseDurationAsync`.
- `Pages/AccountPage.ACC.cs`: the card "AI apps" (`AiAppsCard`, `AiApps`, `AiApp(project)`, `AiAppClientId`, `AiAppTimes`) and `OpenRevokeAiAppAsync`, which returns the `ConfirmDialog`.
- `Pages/StepUpDialog.cs`: "Confirm it's you" with `CancelAsync` and "Sign in again".
- `Pages/OrganizationAuditPage.cs`: the audit of an organization, its rows by action and their cells.
- `AppRoutes.AiApps(code)` and `AppRoutes.OrganizationAudit`.
- `MockApi.MakeSignInStaleAsync` (the hook `staleSignIn`), `RemoveOwnMembershipAsync` and `DeleteProjectAsync` (requests to the mock's API, as if somebody else made the change).

### 3. The recording profile

Some values of these pages differ between two recordings of one commit, so each gets a pattern in `Output:Normalize` with its lines in `RecordingPatternsTests`: the time of day with seconds in the API's own texts (`2026-12-29 18:08:15Z` becomes `<date> <time hh:mm:ss>Z`), and the time a request still waits (`in 15 minutes` or `in 14 minutes` becomes `in 14 minutes`), and the end of an app's access in the first half second after Allow (`in 8 hours` becomes `in 7 hours`, `tomorrow` becomes `in 23 hours`).

### 4. Order of the work

1. The page objects, the tests and the patterns, checked against the mock on desktop and on the phone layout, and against a broken copy of the UI, where each test must fail.
2. The folder and the cases in Testiny, through its MCP server; the ids into `[TestCase]`, and the snapshot of the steps through `CaseStepsSnapshotUpdate`. Ids are never invented: without Testiny the tests are not committed.
3. The catalogue (`test-cases.md`: 263 cases, Access 54), `automation-tests.md` (29 M), `CLAUDE.md` and the review of 424-335.
4. The recordings with `Record-Tests.ps1`, and its table in the description of the pull request.
