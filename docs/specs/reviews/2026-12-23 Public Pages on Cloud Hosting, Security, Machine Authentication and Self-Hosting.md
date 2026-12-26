# Public Pages on Cloud Hosting, Security, Machine Authentication and Self-Hosting

## Overview

This review covers the implementation of [Public Pages on Cloud Hosting, Security, Machine Authentication and Self-Hosting](../2026-12-23%20Public%20Pages%20on%20Cloud%20Hosting,%20Security,%20Machine%20Authentication%20and%20Self-Hosting.md) (Linear [424-274](https://linear.app/424fun/issue/424-274/docs-public-pages-on-cloud-hosting-security-machine-authentication-and)).

- **What changed.** 42for.net has the four pages that the onboarding wizard links to: `/platform/cloud`, `/platform/security`, `/platform/auth-machine` and `/platform/self-hosting`. They are in the sidebar and linked from the introduction. Where the wizard or the legal drafts say more than production does, the pages keep the sentence and say what holds today. The pages around them were corrected on the same facts.
- **How it was checked.** The facts come from the code, the Bicep templates with production's parameters, the anonymous endpoints of production and the legal drafts. Six independent readers then checked the text, four per page and two across all of them, and three more tried to refute their findings. Two further rounds checked the corrections. Section 7 has the numbers.
- **What the owner has to decide** is in section 8: the wizard's texts and the legal drafts are outside this issue and were not changed.
- **Commits:** `ee792a185` (the spec), `f7576a667` (the four pages), `891fc8008` (the pages around them), `acb3381ff` (the corrections of the reviews), `92f1715aa` (the last corrections).

No code, template, workflow or setting changed.

## What Was Done

### 1. Rules for all four pages

- Each page starts with a short summary, says "today" for what production does, and marks what only a deployment of one's own can do.
- **Deviation, a disputed number.** The plan left out the log retention, because the templates say 30 days and Microsoft's documentation says 90 for these tables. The page now says "for up to 90 days", which holds in both cases. A reader took the earlier "for a limited time" for something being held back.
- **Deviation, the wizard's sentences.** The plan kept them as a starting point. Where a sentence doesn't hold, the pages now also name it, so that a reader who comes from the wizard doesn't find a silent contradiction. This concerns "no long-lived keys", "bring your own SSO provider", the manual testing with its "defined timelines", and "every authorization decision is recorded".

### 2. `platform/cloud.md`

All eight parts of the plan. The reviews added:

- who "we" are: 42for Software AB, Sweden;
- that the agreements are drafts, version 0.1, and not in force. The page no longer says that an agreement counts over the page, because today the drafts are wrong where the two differ;
- what Sentry and PostHog get besides the reports: the IP address, details of the browser, and the text of clicked links and buttons. Only the API and `sform` remove patterns of tokens and passwords from error messages; the admin UI doesn't;
- that 365 days for an older key/value version count from the day it was written, so replacing an old password discards the old value at once;
- what neither export holds, and that a pipeline gets secrets only after an Administrator allowed it;
- when the previous version of the API doesn't come back by itself: its package is older than 30 days or unknown.

### 3. `platform/security.md`

All twelve parts of the plan, with the approved text of 424-262 in "Sign-in and identity". Notable:

- **A second remaining risk.** The approved text names WorkOS itself. The decision record also names an account takeover through our WorkOS dashboard or its management key, as "mitigated". The page discloses it, and the 424-262 document says so.
- **Append-only** is said of the access log and the secrets log only. The history of an annotation keeps its newest changes and goes away with the annotation.
- **Security testing** is a table of what runs, what is done by hand, what is planned and not started, and what hasn't been done.
- **Removing a member** ends their own access, not that of the machines they created or of an API key they noted down. The page says what else to check.

Defaults taken where the issue left the choice open, for the owner to change:

| Open point | Taken |
| --- | --- |
| Contact for vulnerabilities | `legal@42for.software`, the address in the draft license agreement. No `security.txt`, because somebody has to keep its expiry date up |
| Standards | OWASP API Security Top 10 (two of its ten points are covered by automatic tests) and OWASP ASVS as the planned checklist, not gone through yet |
| Rewards and timelines | No rewards; the page says that no timelines are published |

### 4. `platform/auth-machine.md`

All ten parts of the plan. The examples were corrected so that they work when copied:

- **GitHub Actions.** The `sform` on nuget.org is from March 2024 and knows no federated machines. The page gives the install step that the linked instructions leave out, the form of the subject for repositories older than 15 July 2026, and what a job needs to get secrets: the scope at the creation, the project's policy, and `sform story config export`.
- **Backup.** The preset has no right to secrets, and a restricted machine can't export. The table of presets says so, because the page on hosting recommends a nightly export.
- **Kubernetes.** The snippet names the service account of the rule, and `STORYTELLER_KEY`, which a .NET service needs instead of `STORYTELLER_PROJECT`.
- **Revocation.** A token that a machine already has works until it ends, up to 15 minutes, also after its trusted issuer was removed. The page says to delete the machine when it has to stop now.
- **Renewal of certificates.** Read from the code, not run: the renewal writes the new thumbprint only to the machine, while the sign-in compares it with the certificate record of the creation. So a renewed certificate is refused, and the page advises against the command.

### 5. `platform/self-hosting.md`

All eight parts of the plan. The reviews added what the repository's own files still send to us or point to: the sign-in and the reports of `sform`, the reports of `2sInitDb`, and WorkOS staging for a local try-out. The page also names the 99 US dollars a month of a custom sign-in domain, the free-tier rule that can stop a deployment, and the value without which a fresh clone's API doesn't start.

### 6. The pages around them

As planned: `.vitepress/config.mjs`, `introduction.md`, `road-map.md`, `documentation/mcp.md`, `cli/sform.md`, `cli/github-action.md`, `documentation/cli.md`, `documentation/cheat-sheet.md`, `decisions.md` and the 424-262 document.

**Not in the plan**, because the new pages would have contradicted them:

- `documentation/index.md` said that every package is on nuget.org and safe to use. The .NET libraries aren't there at all. "Getting the bits" now says so and shows how to build `sform` for the hosted platform and the libraries; `quick-start.md` and `cli.md` point to it.
- `overview.md` and `scalability.md`: the load test has run, and all organizations share one throughput.
- `decisions.md` and `docs/Platform/Storyteller/mcp.md` said that the list of trusted AI apps is empty. Since 2026-12-21 the claude.ai connector is in it.

### 7. Checks

| Check | Result |
| --- | --- |
| `npm run build` of the site | Passed; the four pages are in the build |
| Internal links and anchors of the changed pages | 328, none broken |
| External links and GitHub paths with anchors | 34, all answer. Five GitHub links answered `504` in one run and `200` when repeated |
| `npm test` of the site | 59 passed |
| Pages in a browser: 1440 px light and dark, 390 px | No console error, no page that scrolls sideways; wide tables scroll within themselves on the phone |
| Source build as "Getting the bits" describes | `sform` packed and installed into a temporary folder, `sform --version` answers. The configuration provider and its packages packed, added to an empty console project and built |
| First review: six readers, three verifiers | 113 findings. 92 factual ones confirmed, one open (whether a restore was ever rehearsed), 20 about clarity |
| Second round: three readers of the corrections | 21 findings, all applied |
| Last round: two readers, one of them as a newcomer | 8 findings, all applied. Their corrections were checked by the build, the links and the commands above, not by a further reader |
| CodeRabbit on the pull request | 6 comments in three rounds, all right and applied. The important one: without the mTLS rule, machines can also change secrets, not only read them (`GetSecretRightsAsync` withholds both rights). `auth-machine.md` now says so before it shows how to turn the rule off, that a machine that changes secrets can't be restricted to an annotation, and that `Secrets.Read` with `Configuration.Write` reaches every secret of the view through a binding (`authentication.md` says the same) |

**Not checked:** the example workflow in a real GitHub job, the Kubernetes snippet in a cluster, a self-hosted deployment, and the start of a fresh clone (read from the start validation and its unit test). The WorkOS dashboard settings are taken from their records. The deployment of the pages comes with the pull request and the merge.

### 8. What the owner has to decide

Found on the way. None of it was changed.

1. **The wizard and the DPA promise "no long-lived keys" and mTLS.** Production has certificates off, and a new project starts with API keys.
2. **Secrets for machines** need a change of the policy in every new project (424-333). Solved by 424-480, see section 9.
3. **Security testing.** The wizard and the DPA say that scanning is being rolled out, that manual testing runs, and that findings have defined timelines. No record of any of them was found.
4. **"Bring your own SSO provider"** for an identity provider only in the EU isn't possible on the hosted platform.
5. **"Not even us"** holds only for the client-side level. The draft license agreement says the same of a customer's own key, where our server decrypts.
6. **Retention.** The drafts say 30 days for logs; the tables keep 90 unless they are set. Deletion by day 90 also collides with those logs and with the 90 days of the vault's deleted keys.
7. **The list of sub-processors** leaves the API out of Sentry's entry, and the DPA says that services reach each other with managed identities, which isn't so for Cosmos DB.
8. **The HSM level** isn't proven to use a hardware key on the hosted platform. The pages say not to count on it.
9. **The session in the browser's storage** was accepted "only while the owner and testers are the only users" (424-247). The pages disclose it to everybody.
10. **Renewal of certificates** seems broken (section 4), and **a fresh clone's API** needs a user secret to start (section 5). Both are worth an issue.
11. **A rehearsed restore** isn't recorded anywhere. The page promises no recovery time and doesn't mention a rehearsal.

### 9. Later correction: which machines get secrets (2026-12-26)

[424-480](https://linear.app/424fun/issue/424-480) replaces the rule that the pages described. By default, every machine with a `Secrets.*` scope gets the secrets now, and an Administrator can keep them for federated machines, for machines with a certificate, or for both (**Only these machines get secrets**). So the parts of sections 2, 4 and 6 about "an Administrator allowed it" no longer hold.

- **Rewritten:** "Secrets for machines" and the GitHub Actions steps in `auth-machine.md`. The advice on scopes, restrictions and separate projects stays.
- **Corrected:** `security.md` (machines, and what an assistant can't do), `cloud.md` (the nightly export), `documentation/cli.md`, and `road-map.md`, where the entry about secrets for machines is gone.
- **Taken over from the branch `fix/424-480`** (pull request #287, commit `18276afd9`), so that both branches say the same: `cli/github-action.md`, `cli/sform.md`, `documentation/cheat-sheet.md`, `admin-ui.md` and `using-the-platform.md`. This branch adds only its own links and the note about the old `sform` on nuget.org to them.
- **Order:** the pages describe the new rule, so they are right only once #287 is merged and its API is deployed. This pull request has to come after it.
- **After #287 is merged,** `road-map.md` needs a merge by hand: both branches change the same two places, and this branch's text is the complete one. `quick-start.md` merges by itself, but then says twice that `sform` on nuget.org is too old; one of the two notes can go.
