# Return Path That Normalizes to Another Host

## Overview

This review covers the fix of [424-420](https://linear.app/424fun/issue/424-420/admin-ui-safereturnto-lets-host-through-as-host-so-the-login-pages). `safeReturnTo` now also checks the path it returns, not only the text that came in. A return path such as `/.//evil.example`, which the URL parser turns into `//evil.example`, is refused. On the login page a signed-in user then gets a **Continue** button to `/` instead of a link to another host. The fix was delivered in one phase, as planned in [the spec](../2026-12-15%20Return%20Path%20That%20Normalizes%20to%20Another%20Host.md).

## What Was Done

1. **The answer is checked too (`app/utils/return-to.ts`).** The body is now the exhibition SPA's fixed copy, word for word, comment included. The path is built once and returned only when the origin is the same and the path does not start with `//`. The signature, the checks of the input, the `catch` and the JSDoc did not change. Git gives both files the same blob (`39d437b19`, compared with `origin/feat/424-361:src/Platform/Exhibition/ui/src/app/utils/return-to.ts`; PR #236 is still open).

2. **Unit tests of the function (`test/unit/utils/shell.test.ts`).**
   - Kept paths: `/a//b` (two slashes inside a path lead nowhere else) and `/acme/../orgs` → `/orgs` (a dot segment that stays on the origin is still followed, normalized).
   - A new `it.each` refuses the six inputs of the issue that normalize to a protocol-relative address: `/.//evil.test`, `/%2e//evil.test`, `/.\/evil.test`, `/..//evil.test`, `/a/..//evil.test` and `/.//evil.test/apps?x=1#y`. As planned, they use the file's `evil.test` instead of the issue's `evil.example`.

3. **Unit tests of the AuthKit service (`test/unit/boot/auth.test.ts`).**
   - `signInState({ returnTo: '/.//evil.test' })` → `{ returnTo: '/' }`, beside the `//evil.test` case.
   - The callback is tested in a new `it` ("drops a returned path that normalizes to another host"), not inside the step-up test. The spec left this open. A test of its own keeps the step-up test about the step-up. After `onRedirectCallback({ state: { returnTo: '/.//evil.test' } })`, `consumeReturnTo()` is `undefined`, so `/callback` falls back to `/`.

4. **The login page (`test/e2e/onboarding.spec.ts`).** The tests sit beside the sign-in page's other tests. One test per case, for the default signed-in mock user, opens `/login?returnTo=<encoded path>`. It checks that the page names the user and that **Continue** (`getByRole('link', { name: 'Continue', exact: true })`) has the expected `href`:
   - `/acme/billing/default/annotations` keeps its path. This shows the button follows `returnTo` at all.
   - `/.//evil.example` gets `/`.

   The test checks the `href` without a click, because `/` redirects on. It runs on desktop and on mobile.

5. **The tests failed before the fix.** They were written and run before change 1:
   - All 8 new unit checks failed: the six inputs, `signInState`, and the callback.
   - The refused case of the e2e test failed on desktop and on mobile. The page rendered **Continue** as `<a href="//evil.example" rel="noopener noreferrer">`: Nuxt UI took the target as external, as the issue expected from its source. This settles the issue's first two "Not verified" points.
   - All of them pass after the fix.

6. **Not changed, as planned.** These stay as they were:
   - the UI automation test ACC-SGN-04 (Testiny case 19) at first; it was extended afterwards, in the same pull request (section 10);
   - `callback.vue` and `mock/auth.ts`;
   - the API, the SDK and the docs;
   - the two copies of the function, which are still not shared.

7. **Checks** (in `src/Platform/ui.admin/src`, Node 26, npm 10):
   - `npm run lint`: passes. Its three `no-shadow` warnings are in other files and older.
   - `npm test`: 157 files and 3295 tests pass.
   - `npm run build`: passes.
   - `npm run test:e2e` on `onboarding.spec.ts` and `accessibility.spec.ts`, desktop and mobile: 222 tests pass.
   - `prettier --check` reports `test/unit/boot/auth.test.ts`. It reported the file before this change too (long lines in its existing tests), and CI does not run Prettier. The added lines are formatted.

   The build rewrites the generated `app/*.d.ts` files with other line endings, so they were restored before the commit.

8. **An adversarial review of the change** ran as three independent reviewers (bypasses, regressions, tests against the plan), each followed by a skeptic who tried to refute the findings.
   - **No bypass.** About 13 million inputs were fuzzed in Node and 3 million in headless Chromium. The building blocks were dots, slashes, backslashes, their percent-encodings, whitespace and control characters, Unicode look-alikes and schemes, against three origins. Each accepted answer was checked as Nuxt UI decides an external link (`ufo` `hasProtocol` with `acceptRelative`), as `router.resolve` of vue-router 5.4 resolves it, and as an `<a href>` resolves in Chromium. No answer left the origin. Values that are not strings, and unusual origins, fail closed.
   - **No regression.** The app builds its return paths from the router's `fullPath` or from the browser's location, and both have no dot segments by then. Organization, project and view names cannot be `.` or `..`. So no path that the app makes itself is refused now. A query or a hash with `//` is still kept.
   - **Tests against the plan.** No gap, apart from this review, which was still to be written.

9. **Found on the way, outside this issue.** A route parameter of the app can carry a slash or a backslash, and some links put it into a path as it is. Opening `/%2Fevil.example` (or `/%5Cevil.example`, `/%2F%2Fevil.example`) gives the sidebar's **Overview** entry the `href` `//evil.example` (or `/\evil.example`, `///evil.example`). This was seen in the e2e build. Each of these leads to another host.
   - The source is `app/utils/navigation.ts:147`, ``{ label: 'Overview', to: `/${org}` }``. The same pattern is in `app/components/shell/ContextSwitcher.vue:44` and in the redirect of `app/pages/[org]/[project]/index.vue`.
   - It is an open redirect of the same kind, but it does not go through `safeReturnTo` and does not come from this change. It is left for a follow-up issue. Two possible fixes: encode the parameters when the links are built (a location with `params`, or `encodeURIComponent`), or have the context guard reject names with `/` or `\`.

10. **ACC-SGN-04 checks the normalized path too (added on 2026-12-16, after the review).** Testiny case 19 has a new step 5, "Open /login?returnTo=/.//evil.example", expecting that **Continue** points to `/`. The steps after it moved to 6–9.
   - `src/Platform/UI.Admin.AutomationTests/src/Tests/Access/SignInTests.cs`: `SignIn_LoginPage_HandlesReturnPathAndErrors` has `Step(5, "Open the login page with a return path that normalizes to a protocol-relative one")` with `Routes.Login(returnTo: "/.//evil.example")` and the `href` check. The later steps are renumbered.
   - `Narration/case-steps.json`: only case 19 was changed, by hand, to match Testiny. A full `CaseStepsSnapshotUpdate` would also have brought in other cases that changed since the snapshot was read.
   - The narration checks (`Category=Narration`) pass.
   - `scripts/Record-Tests.ps1 -Selection Cases -Cases 19` recorded the test in Playwright's Linux image against the mock and published the recording to case 19 with its QA review (commit `dde5190`). The test passed. The review's verdict is "gaps": 6 of 9 steps are covered, including the new step 5. The 3 partial steps were already in the test before this change: step 1 (the user's name and only one organization), step 7 (the query of the URL) and step 8 (the link 'Open the app'). They were closed in a second commit (`539badc`):
     - step 1 checks the heading 'Organizations', the target project's link and that the user menu names a user; its expected result in Testiny (and in the snapshot) now says exactly that;
     - step 7 checks `error=access_denied` of the login URL with a Playwright assertion (`ToHaveURLAsync`) instead of `App.ExpectAtAsync` and `App.ExpectQueryAsync`, whose wait the review did not count as a check;
     - step 8 checks that 'Open the app' links to `/`.

     The narration and `Checks` categories pass. The test was recorded again and published to case 19; its review covers every step.
