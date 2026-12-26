# Public Pages on Cloud Hosting, Security, Machine Authentication and Self-Hosting

Linear: [424-274](https://linear.app/424fun/issue/424-274/docs-public-pages-on-cloud-hosting-security-machine-authentication-and). Line numbers refer to `79f187eb6`. The API of production runs `c912deaab`, whose `src/Platform` is the same.

## Problem

The onboarding wizard of the admin UI sends every new user to four pages of 42for.net: `/platform/cloud`, `/platform/security`, `/platform/auth-machine` and `/platform/self-hosting`. All four answer `404` (checked on 2026-12-23). They are also the pages on which a customer decides whether to trust the platform with their configuration and secrets, so each has to be concrete, in plain language, and true: no page may claim what the code or the deployment doesn't do.

## Current State

**The links.** `src/Platform/ui.admin/src/app/utils/onboarding.ts:68-77` (`residencyLinks`, `securityLinks`) and `src/Platform/Exhibition/ui/src/app/utils/wizard.ts:78-91` (`exhibitionFacts`). The sidebar of the site is `docs/42for.net/.vitepress/config.mjs`; no page of the four is in it.

**What exists already.**

- The approved text about WorkOS: section 1 of `docs/Platform/Storyteller/legal/424-262 Wording for the trust page, the DPA annex and the ISO 27001 supplier notes.md`, and `docs/Platform/Deployment/decisions.md`, "Who can sign in as a user". Neither is published.
- The legal documents at `42for.software/legal/…`: version 0.1, drafts that wait for a lawyer.
- Pages to link to rather than repeat: `cli/sform.md` ("Sign in from a pipeline"), `cli/github-action.md`, `platform/admin-ui.md`, `platform/live-demo.md`, `platform/scalability.md`, `platform/parts/early-access.md`.
- The technical documents in `docs/Platform/` on GitHub: `authentication.md`, `key-values.md`, `access-audit.md`, `mcp.md`, the production runbook and cookbook.

**The three safeguards run in production.** Refused impersonation (424-262), the access audit (424-263) and the recent sign-in (424-264) are in the history of `c912deaab`, which `GET v1/health/build` answers, and `v1/auth/configuration` answers with the step-up on, 600 seconds. So the pages state them without a condition.

**Where the wizard or the legal drafts say more than production does.** Found by reading the code, the Bicep templates and the live anonymous endpoints:

| Statement | What production does |
| --- | --- |
| Machines: "No stored passwords, no long-lived keys … its own mTLS certificate or a federated token" (wizard, DPA) | Both certificate kinds are off (`main.bicep:171-175`), client certificates are off (`modules/functions.bicep:403-404`). A new project enables only `ApiKey`, a key without an expiry (`MachineAuthenticationPolicies.cs:17`); `Federated` works once an Administrator enables it. |
| Secrets for machines | `RequireMtlsForSecretDelivery` is on in every new project (`KeyValuePolicy.cs:16`), so no machine gets a secret until an Administrator turns it off (424-333). |
| "nobody else can read them, not even us", in one sentence with keys in our vault and your own key (wizard, DPA) | Holds only for the client-side level (`Hyok`). The server decrypts `Standard`, `Hsm` and `Byok` (`KeyValueProtection.cs:33-36`). |
| Everything "stored and processed only in the EU (Sweden)" (wizard) | Holds for the customer's content. Error reports and analytics are in Germany and can hold names of organizations, projects, views and keys; sign-in data is at WorkOS in the USA; the admin UI's files come from a global network. |
| "The same applies to all AI data processing within the platform" (wizard) | No hosted service calls an AI model. DPA section 11 says so. |
| "Need an EU-only identity provider? Bring your own SSO provider" (wizard) | No such feature exists on the hosted platform, and SSO through WorkOS would still pass the USA. An own provider means an own deployment. |
| Automated scanning is being rolled out, manual testing, recognised standards, "defined timelines" (wizard, DPA) | No scanner is in any workflow. No record names a standard, a manual test plan or timelines. |
| Logs are kept 30 days (DPA, privacy policy) | The workspace default is 30 days (`modules/monitoring.bicep:14`); by Microsoft's documentation the Application Insights tables keep 90 days unless each is set, and none is. |
| "AI apps read only" (`road-map.md`, `documentation/mcp.md`) | One app is trusted and may write: the claude.ai connector (`prod.bicepparam:146-148`, live since 424-449). No app gets a secret value. |

## Proposed Changes

### 1. Rules for all four pages

- **Reader:** somebody who decides whether to trust the platform. Plain words, a short summary first, every special word explained where it is first used. Depth is behind links to the technical documents.
- **Status words.** A page says "today" for what production does, and names what is off or planned as such. The hosted platform is the default; what only a deployment of your own can do is marked.
- **Where the wizard and reality differ,** the page keeps the wizard's sentence as its starting point, says exactly what it covers, and never repeats the part that doesn't hold. The wizard's own texts and the legal documents stay as they are: they are outside this issue, and the review lists what their owner has to decide.
- **No number that isn't in the code, the templates or a public measurement,** and none that is disputed (the log retention).
- **Nothing that helps an attacker** and isn't already a deliberate, public decision: no open findings, no alert counts, no internal ids.

### 2. `platform/cloud.md`, "Cloud hosting"

1. In short.
2. Where your data is: a table of the data, the service and the place (Azure Sweden Central; Germany for error reports and analytics; WorkOS in the USA; the static files of the admin UI on Azure's global network, their resource registered in East US 2).
3. What "only in the EU (Sweden)" covers, with AI processing: the platform runs no AI model on your data; a future feature would run in the EU with a new sub-processor announced 30 days ahead; your own assistant isn't part of the platform.
4. Sub-processors: the wizard's four, with the link to the full list; what WorkOS receives and what it never sees; what error reports and analytics hold, and how to turn them off.
5. Availability, backups and recovery: one region and no standby, no SLA, scale to zero, shared capacity; continuous backup of 7 days that restores the whole database, no self-service restore, no promised recovery time; what you undo yourself (deleted annotations, versions); your own copy through the exports; how a release is deployed, checked and rolled back.
6. When you leave.
7. The exhibition: what its members see of each other.
8. The agreements.

### 3. `platform/security.md`, "Security"

1. In short.
2. Secrets: the protection levels, who can read each, what "not even us" covers and what it doesn't, what a wrongly placed secret means.
3. Roles, from Reader to Owner, with `ContributorWithSecrets`; organization and project roles are separate; a change applies from the next request.
4. Sign-in and identity: the approved text of 424-262 (who verifies you, how we limit who can sign in as you, the risk that remains, if you don't accept WorkOS).
5. The recent sign-in and the audit logs: what each covers and doesn't, and that append-only is a property of the platform's API.
6. Machines in short, with the link to `auth-machine`.
7. AI assistants: the person's role, no secret value for any app, read only unless trusted, what an assistant still reads.
8. How we run the platform: separated organizations and their tests, deployments, encryption in transit, who can reach production.
9. Security testing: what runs today, what is being added, and the lists we measure against.
10. Reporting a vulnerability.
11. Compliance: GDPR and the DPA; working towards ISO 27001 without a certification.
12. What isn't there yet.

Decisions that the issue leaves open, taken here as defaults the owner can change in the pull request:

- **Standards.** The page names the OWASP API Security Top 10 for what the automated tests cover already (object level and function level authorization) and the OWASP ASVS as the list for the wider programme, both as our own yardstick and without an assessment.
- **Timelines.** None is recorded, so the page doesn't promise any.
- **Contact.** `legal@42for.software`, the address the Customer License Agreement names for reports. No `security.txt`: it needs an expiry date (RFC 9116) that somebody keeps up.

### 4. `platform/auth-machine.md`, "Authentication of machines"

1. In short: what a machine is.
2. The credential kinds in a table: what the machine holds, how long it lives, and where it works (hosted or your own deployment).
3. The machine authentication policy of a project.
4. Federated machines: how the exchange works (a diagram), trusted issuers, rules, the token endpoint of RFC 8693, a token of 15 minutes; steps for GitHub Actions and for Kubernetes with the hosted addresses.
5. API keys: stored as a hash, shown once, without an expiry; how to change one.
6. Certificates (mTLS): lifetime, renewal, shared certificates, certificate plus API key; off on the hosted platform.
7. Secrets for machines: the mTLS rule, why it exists, and what turning it off opens.
8. Scopes, presets and the restriction to an annotation.
9. `sform`, the GitHub Action and the libraries, as links.
10. Stopping a machine: what takes effect when.

### 5. `platform/self-hosting.md`, "Self-hosting"

1. In short: MIT, your Azure subscription, not a packaged product.
2. Hosted or your own: a comparison.
3. The identity provider: AuthKit, Entra ID or Keycloak against the API, the MCP server, the admin UI, `sform`, invitation emails and the recent sign-in; one per deployment; switching orphans the accounts; the templates configure AuthKit only.
4. What you need, the steps in short (13 phases of the runbook), what you maintain, and what it costs at low use.
5. What to change before others use it: the wizard's texts, the telemetry of `sform`.
6. Limits today.
7. Support and license: MIT, as is, issues on GitHub, `hello@42for.software` for a dedicated deployment. The issue leaves the support offer open, so the page promises none.
8. Try it on your computer first.

### 6. The pages around them

- `.vitepress/config.mjs`: the four pages after "Scalability", in the wizard's order: Cloud hosting, Security, Authentication of machines, Self-hosting.
- `introduction.md`: links to the four pages where it names the EU, secrets and running it yourself. It stays the first page for a newcomer.
- `road-map.md`: the item about these pages goes from "What is next" to "What exists"; the AI apps line and the load test (done in December 2026) are corrected.
- `documentation/mcp.md`: which apps may write on the hosted platform.
- `cli/sform.md`, `cli/github-action.md`, `documentation/cli.md`, `documentation/cheat-sheet.md`: a sentence each where they recommend a certificate machine, because the hosted platform takes no certificates yet.
- `docs/Platform/Deployment/decisions.md`: the new pages join "Change them together", and "Wording for the trust page" names `platform/security.md` as that page. The 424-262 wording document says where its section 1 is published.

### 7. Checks

- `npm run build` of the site: VitePress fails on a dead internal link. `node --test "test/*.test.mjs"`.
- Every link of the two wizards has a built page; every anchor used by the new pages exists; every external link answers.
- The pages in a browser, at desktop and phone width.
- An independent check of every claim against the code, the templates, the wizard and the legal documents, and a read by somebody new to the platform.

## Out of scope

The wizard's texts, the legal documents, an automatic check of the wizard's links (424-331), secrets for machines by default (424-333), `security.txt` and the GitHub security settings.
