# Return Path That Normalizes to Another Host

Linear: [424-420](https://linear.app/424fun/issue/424-420/admin-ui-safereturnto-lets-host-through-as-host-so-the-login-pages) — Admin UI: safeReturnTo lets "/.//host" through as "//host", so the login page's Continue button can lead to another site.

## Problem

The admin UI follows a return path after a sign-in. `safeReturnTo` is the one check that keeps this path on the admin UI's own origin. It checks the text that came in, but it returns the text that the URL parser made of it.

The parser drops dot segments. So `/.//evil.example` passes every check of the input and comes back as `//evil.example`. A browser reads a link to `//evil.example` as a link to another host.

A link to the real admin UI can carry such a path:

```
https://app.2s.42for.net/login?returnTo=/.//evil.example
```

A signed-in person sees "You are signed in as …" and a **Continue** button. The button's target is the checked path, `//evil.example`. Nuxt UI's `ULink` treats a target with two leading slashes as external and renders a plain `<a href="//evil.example">`. One click on a button of the real admin UI leads to the other site: an open redirect. It does not leak a token: the return path carries none.

The exhibition SPA has a copy of the function. The review of [424-361](https://linear.app/424fun/issue/424-361/create-real-exhibition-playground-for-2s-platform) found the gap there and fixed the copy in PR #236 (commit `88137b4b0`). The admin UI was left for this issue.

## Current State

**The function** (`src/Platform/ui.admin/src/app/utils/return-to.ts`):

```ts
export function safeReturnTo(value: unknown, origin: string = location.origin): string | undefined {
  if (typeof value !== 'string' || !value.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) {
    return undefined
  }

  try {
    const url = new URL(value, origin)
    return url.origin === origin ? `${url.pathname}${url.search}${url.hash}` : undefined
  } catch {
    return undefined
  }
}
```

Run in Node 26 with the origin `https://app.2s.42for.net` (2026-12-15):

| Input | Result today | Should be |
| --- | --- | --- |
| `/.//evil.example` | `//evil.example` | refused |
| `/%2e//evil.example` | `//evil.example` | refused |
| `/.\/evil.example` | `//evil.example` | refused |
| `/..//evil.example` | `//evil.example` | refused |
| `/a/..//evil.example` | `//evil.example` | refused |
| `/.//evil.example/apps?x=1#y` | `//evil.example/apps?x=1#y` | refused |
| `/%2E%2E//evil.example`, `/./\evil.example` | `//evil.example` | refused (same gap, other spellings) |
| `//evil.example`, `/\evil.example` | refused | refused |
| `/a//b` | `/a//b` | `/a//b` (two slashes inside a path lead nowhere else) |
| `/.%2F/evil.example`, `/ /evil.example` | `/.%2F/evil.example`, `/%20/evil.example` | the same: an encoded slash or space is not a separator |
| `/orgs` | `/orgs` | `/orgs` |

**Its callers:**

| Place | Use | Effect of `//host` |
| --- | --- | --- |
| `app/pages/login.vue:18`, `:55` | `?returnTo=` becomes the target of **Continue** (`<UButton :to="returnTo">`) for a signed-in user | a link to the other host: the hole |
| `app/pages/login.vue:24` → `app/stores/session.ts:143` | the same value is the sign-in's return path | comes back in the callback's state (next row) |
| `app/boot/auth.ts:69` (`signInState`), `:198` (`onRedirectCallback`) → `app/pages/callback.vue:24` | the AuthKit state's `returnTo`, followed with `router.replace` | Vue Router keeps a string as a path of the app |
| `app/mock/auth.ts:47` | the mock's return path from `sessionStorage` | mock mode only |

All of them go through the one function, so the fix belongs there.

**The tests:**

- `test/unit/utils/shell.test.ts:10-24` keeps `/orgs` and a path with a query and a hash, and refuses `https://evil.test/`, `//evil.test/x`, `/\evil.test`, `javascript:alert(1)`, `orgs`, `42` and `undefined`. No input only becomes `//host` after parsing.
- `test/unit/boot/auth.test.ts:288` checks `signInState({ returnTo: '//evil.test' })` → `/`; `:246-258` checks the callback's `returnTo` with `/orgs` and `/acme` only.
- No Playwright test (`test/e2e/`) opens `/login` with a `returnTo`. The sign-in page's tests are in `test/e2e/onboarding.spec.ts:528-551`. The UI automation test ACC-SGN-04 (`src/Platform/UI.Admin.AutomationTests/src/Tests/Access/SignInTests.cs:113`, Testiny case 19) checks `//evil.example/x` → `/` against a deployed admin UI.

**The model** (`src/Platform/Exhibition/ui/src/app/utils/return-to.ts` on `feat/424-361`, PR #236 still open):

```ts
const url = new URL(value, origin)
// The parser drops a dot segment, so "/.//host" passes the checks above and comes out as "//host": the answer
// is checked too, not only what was typed.
const path = `${url.pathname}${url.search}${url.hash}`
return url.origin === origin && !path.startsWith('//') ? path : undefined
```

## Proposed Changes

### 1. Check the answer too (`app/utils/return-to.ts`)

Take the body of the exhibition SPA's fixed copy word for word, comment included: build the path once, and return it only when the origin is the same and the path does not start with `//`. The signature, the checks of the input and the `catch` stay. The JSDoc stays as it is (it already promises "never … a protocol-relative //host").

Why the check of the answer is enough:

- For a special scheme (`https:`), the URL parser turns every `\` of the path into `/` and percent-encodes spaces and other whitespace (tabs and newlines it drops before parsing). So the answer's path starts with `/` followed by a character that is neither `/` nor `\` (or by an encoded `%2F` / `%5C`, which a browser does not read as a separator), or with `//`. Only the second is protocol-relative, and that is what the new check refuses.
- `hasProtocol(to, { acceptRelative: true })` of `ufo`, which `ULink` uses to call a target external, matches `^([/\\]\s*){2,}[^/\\]`. After the fix no answer starts with two slashes, and the parser never leaves a raw `\` or whitespace in a path, so no answer can match it.

The two copies keep the same body; sharing the function between the two apps is not part of this issue.

### 2. Unit tests of the function (`test/unit/utils/shell.test.ts`)

Extend `describe('safeReturnTo')` in its present style (origin `https://admin.test`):

- keeps: add `/a//b` (with a comment that two slashes inside a path lead nowhere else) and `/acme/../orgs` → `/orgs` (a dot segment that stays on the origin is still followed, normalized);
- a new `it.each`: refuses `/.//evil.test`, `/%2e//evil.test`, `/.\/evil.test`, `/..//evil.test`, `/a/..//evil.test`, `/.//evil.test/apps?x=1#y`, which normalize to a protocol-relative address;
- the present refusals stay.

The issue's table uses `evil.example`; the admin UI's tests use `evil.test`, so the new cases use `evil.test` too.

### 3. Unit tests of the AuthKit service (`test/unit/boot/auth.test.ts`)

The function guards two more places that the issue names. One line each:

- `signInState({ returnTo: '/.//evil.test' })` → `{ returnTo: '/' }` next to the present `//evil.test` case (the sign-in the app starts itself, `auth.ts:69`);
- in "records the step-up only when the callback brings its marker back", or a new `it` beside it: `onRedirectCallback({ state: { returnTo: '/.//evil.test' } })`, then `consumeReturnTo()` is `undefined` (the callback, `auth.ts:198`, so `/callback` falls back to `/`).

### 4. One Playwright test of the login page (`test/e2e/onboarding.spec.ts`)

Beside the sign-in page's tests (`the sign-in page offers AuthKit after signing out`), a test for the default signed-in mock user:

- open `/login?returnTo=<encoded path>` with `openApp`;
- for `/acme/billing/default/annotations`: **Continue** (`getByRole('link', { name: 'Continue', exact: true })`) has the `href` of that path, so the test proves the button follows `returnTo` at all;
- for `/.//evil.example`: **Continue** has the `href` `/`.

The test asserts the `href` without a click: `/` itself redirects on to another page of the app.

CodeRabbit's plan put this test into `test/e2e/navigation.spec.ts` and checked only the refused path. The sign-in page's tests already live in `onboarding.spec.ts`, and a check of the followed path keeps the refusal from passing for a button that ignores `returnTo`, so both are taken from there.

The test is written and run **before** change 1: it must fail on the old function (`href` `//evil.example`) and pass after it. The same holds for the unit tests of changes 2 and 3.

### 5. Not changed

- **The UI automation test ACC-SGN-04** (`SignInTests.cs`, Testiny case 19). A new check there would change an automated test, which needs its narration, a new recording with `scripts/Record-Tests.ps1` and its publication to Testiny. The Playwright test of change 4 covers the same page with the mock; extending case 19 is left as a follow-up.
- **`app/pages/callback.vue` and `app/mock/auth.ts`.** They take the checked value; the fix reaches them through the function.
- **Docs, API, SDK.** No behavior that the docs describe changes: a refused path was always meant to fall back to `/`.
- **Sharing the function** between `ui.admin` and the exhibition SPA.

### 6. Checks

In `src/Platform/ui.admin/src` (Node 26 locally: `NODE_OPTIONS=--no-experimental-webstorage` for Vitest):

- `npm test -- test/unit/utils/shell.test.ts test/unit/boot/auth.test.ts` (fails before change 1, passes after it), then `npm test`;
- `npm run lint`, `npm run build`;
- `npm run test:e2e -- test/e2e/onboarding.spec.ts` (desktop and mobile; fails before change 1 for the refused path);
- the body of `safeReturnTo` compared with `git show origin/feat/424-361:src/Platform/Exhibition/ui/src/app/utils/return-to.ts`.

One `fix(platform)` commit for the code and its tests, after the commit of this spec.
