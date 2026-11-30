# Replace the Under-Development Signs on 42for.net and Make the Exhibition the Live Demo

Linear: 424-338, a launch blocker of 424-329 (number 9, "The docs say 'under development'").

## Problem

The public pages of the 2S Platform on 42for.net tell a newcomer to leave:

- the first page, `platform/introduction`, carries a red badge "40% done" and a red box "The platform is under development";
- `platform/overview`, `cli/sform` and `cli/github-action` repeat the red box, and the overview marks the AI of the supervisor "under the development";
- `platform/live-demo` says "The live demo is under development and will be revealed soon", although the exhibition has run in production since 23 November 2026 and the onboarding of the admin UI offers it to every newcomer;
- `platform/road-map` plans versions 0.9 to 1.3 with items that exist already (units, the .NET SDK, the SPA with the graph), items that nobody works on (an API gateway, packages for Durable Functions) and nothing that is really next (publishing the packages, plans and limits, AI apps that may write);
- the introduction starts with the modulith and the three "actors" as if all three ran. A person who comes with a configuration or secret problem does not recognize it, and the supervisor and the scheduler are stubs.

The owner wants one honest note instead of the signs, the exhibition as the live demo, a road map with what exists, what is next and what is only an idea, one sentence for the chosen audience at the top of the introduction, and the wording of the onboarding wizard.

## Current State

### The pages

| File | Lines | What it says |
| --- | --- | --- |
| `docs/42for.net/platform/introduction.md` | 1 | `# Introduction of 2S platform <Badge type="danger" text="40% done" />` |
| | 3–5 | `::: danger` "The platform is under development. See [the road map](road-map)." |
| | 7–27 | the 2S name, an info box about the modulith, the three actors (Storyteller, Supervisor, Scheduler & Initiator) as one system, open source or "Software as Service (SaS)" with "extra polish tooling plus reporting", and a link to the live demo "where is a reference example of the modulith" |
| | 29–41 | "The annotation guide" and "For developers" (links to the concept pages and the developer guide; keep) |
| `docs/42for.net/platform/overview.md` | 3–5 | the same red box |
| | 111–121 | `## Supervisor` in the present tense ("There is a secured web UI or CLI client", "comes with a simple SDK library") and a tip "Try AI to detect anomalies" with `<Badge type="warning" text="under the development" />` |
| | 123–127 | `## Scheduler & Initiator` in the present tense |
| `docs/42for.net/platform/live-demo.md` | 1–3 | "The live demo is under development and will be revealed soon." |
| `docs/42for.net/platform/road-map.md` | 1–35 | versions 0.9, 1.0, 1.1, 1.2 and 1.3 |
| `docs/42for.net/cli/sform.md` | 3–5, 7 | the red box with an absolute link `/platform/road-map`; "the **2S** platform, consisting of a storyteller, supervisor, and scheduler" |
| `docs/42for.net/cli/github-action.md` | 3–5 | the red box |
| `docs/42for.net/platform/using-the-platform.md` | 3 | "Supervisor and the scheduler sit beside it; they are introduced in the overview and mature on the road map." |
| `docs/42for.net/platform/annotations.md` | 85 | "The scheduler actor that fires units is further along the road map." |

`docs/42for.net/.vitepress/config.mjs` has one sidebar; the `2S Platform` group ends with `Live demo` and `Road map`. There is no `srcExclude`, so every `.md` under `docs/42for.net` is a page. `docs/42for.net/platform/images/` holds two Miro diagrams that no page uses. The site builds without dead links today (`npx vitepress build`).

### What exists, checked on 30 November 2026

- **Storyteller is the product.** The API (`src/Platform/Storyteller/Api.Functions`, routes in `src/Definitions.cs`), the admin UI (`src/Platform/ui.admin`), `sform` (`src/Platform/Cli`), the GitHub Action (`src/Platform/GitHubAction`), the MCP server (`src/Platform/Storyteller/Mcp`), the .NET packages (`src/Libraries/Platform/Storyteller/*`, `Sdk.NSwag`, `KeyValues.ClientEncryption`), the TypeScript SDK and the conformance suite. Production runs in Azure Sweden Central (`src/Platform/Deployment/parameters/prod.bicepparam`: `location = 'swedencentral'`, `appHostName = 'app.2s.42for.net'`, `apiHostName = 'api.2s.42for.net'`).
- **Supervisor and Scheduler are stubs.** Supervisor has two "Hello, World" functions (`src/Platform/Supervisor/Api.Functions/src/SimpleFunctions.cs`), Scheduler only a `Program.cs`. Neither is deployed, and no open issue plans them. Units exist in the model (`unt`, `uxe`); nothing runs them.
- **Old road map items that exist:** annotations and configuration (far beyond "basic"), units, the CLI, the SPA with the graph (`ui.admin/src/app/pages/[org]/[project]/[view]/graph.vue`), the .NET SDK, a Storyteller SDK in C# and TypeScript. Not started: the supervisor's queue and stream, the scheduler's API and bus, an API gateway, packages for Durable Functions, AI anomaly detection, quotas and payments.
- **Not published in a current version.** 424-330 found on 24 November that the eight packages of the release workflow answer 404 on nuget.org, the newest `42.Platform.Cli` there is `0.8.33-alpha` of March 2024, and npm has `@42for.net/2splatform.sdk` `0.8.2`. `cli/sform.md` and `cli/github-action.md` ("Until sform is published") say so; the developer guide (`platform/documentation/index.md:119`) was written as if the packages were published, ahead of 424-330.
- **The hosted platform's limits:** one region, the free tier of Cosmos DB shared by every organization, no plans or rate limits (424-334, 424-234), no load test yet (424-244), every MCP client app reads only and reveals no secret (`prod.bicepparam`, `mcpUntrustedClientRestrictions`), certificate machines are off (`main.bicep`, `disabledCredentialKinds`). No SLA wording exists anywhere in the docs or the admin UI.

### The exhibition

- `docs/Platform/Storyteller/access.md#exhibition`: the demo project of a deployment, which any signed-in user may join as a **Reader**, without an invitation; the view `default`. A Reader reads annotations, configurations (resolved: a public pair binds, a secret stays as stored), schemas, templates, views and the key/value pairs without secret values, and changes nothing. The owner of the exhibition sees every visitor in its member list.
- Production: organization `fourth-wall`, project `toons-and-tyrants` (`prod.bicepparam`; `docs/Platform/Deployment/decisions.md`, since 2026-11-23), seeded from the data set `exhibit` (`src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/`): 30 annotations, 30 configurations, 11 schemas, 3 templates gated per company with JSON-e, 20 key/value pairs, and project settings with the type names Company, Department, Solution, Application, AppUsage, Job and JobInstance.
- The way in: `https://app.2s.42for.net` (the home page `docs/2s.42for.net/site/index.html` sends "Start free" and "Look around the exhibition" there). The onboarding's step **Exhibition** with **Show me the exhibition**, **Continue with the exhibition only** in the last step, or **Join the exhibition** on Organizations later; **Leave project** on the project's Settings (`docs/42for.net/platform/admin-ui.md`, lines 10–19 and 33).
- Pictures: the admin UI's visual tests keep a screenshot of the wizard's step (`src/Platform/ui.admin/src/test/e2e/__screenshots__/onboarding-exhibition-desktop-light.png`, 1440×900, the mock user Ada Lovelace). The mock API of the admin UI has no exhibit data (its exhibition `exhibition/exhibition` is generated), and it evaluates no JSON-e, so only screens that need the annotations and the project settings show the exhibit as it is: the tree and the graph.

### The wizard's wording

Every text of the onboarding is in `src/Platform/ui.admin/src/app/utils/onboarding.ts`:

- the product is "the 2S Platform", the app "2S Admin";
- "Built to tame the configuration mayhem of complex systems and fast-growing application catalogs, AI-made ones included.";
- "The platform is free to use while we shape its pricing. When pricing arrives, it will apply to every customer, existing ones included, and you will hear from us well in advance. It will be based on usage, not on seats, with a generous free tier.";
- "All customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden).";
- the exhibition: "Join the exhibition", "Step into Fourth Wall Software, a fictional software house whose customers include Acme Corp and Globex. See how the platform keeps their CRM, HR and CAD solutions configured.", "Explore 30 annotations, configurations that resolve live, the graph that ties them together, and the schemas and templates behind them.", "Show me the exhibition", "Adds the demo project to your account as a Reader. Nothing you do there can break it: you join read-only.", "Continue with the exhibition only".

The wizard's **Documentation** link opens `https://42for.net/platform/introduction`, so the introduction is the first page a newcomer reads. No text of the wizard says "early access", "preview", "beta" or "SLA".

### The audience

The plan of 24 November ("On-ramp for AI Teams", not committed) names small teams that build with AI agents as the first audience. The issue adds B2B teams with configuration per customer; the examples (`platform/examples/index.md`) and the annotations page already speak to "a B2B product that is a little different for every customer".

### Related work not to repeat

- 424-325, the developer guide (`platform/documentation/`), is merged: install, quick start and package pages stay there.
- 424-274 will add `platform/cloud.md`, `security.md`, `auth-machine.md` and `self-hosting.md`, which the wizard links already. This change does not write their content and does not link them while they do not exist (the build would fail on dead links).
- 424-330 will publish the packages and remove the workarounds of the CLI pages.

## Proposed Changes

### 1. One early-access note

A single partial, `docs/42for.net/platform/parts/early-access.md`, included where the red boxes were, with `<!--@include: ../platform/parts/early-access.md-->` (or the path relative to each page). `config.mjs` gets `srcExclude: ['**/parts/**']`, so the partial is no page of its own. Its links are absolute (`/platform/road-map`), because an included file's links resolve against the including page.

The note is an `::: info Early access` box (blue, not red), short, in the wizard's words:

- the hosted platform runs in the EU (Sweden) and is free to use while we shape its pricing;
- what works today: the catalog and its configuration, key/value pairs and secrets, the admin UI, `sform`, the GitHub Action and the MCP server;
- what it does not have yet: an SLA (no promise of availability or support response times), plans and limits; the newest packages arrive as prereleases;
- a link to the road map and to the live demo.

It is included on `platform/introduction.md` (after the audience sentence), `platform/overview.md`, `cli/sform.md` and `cli/github-action.md`. The `40% done` badge goes. No page says "under development" afterwards.

### 2. The introduction

1. Title `# Introduction to the 2S Platform`, without a badge.
2. The audience sentence at the top: 2S keeps the configuration and secrets of every application in one catalog that knows your customers, for small teams that build with AI and whose agents add applications faster than anyone can keep their settings in order, and for B2B teams whose product is set up a little differently for every customer. The wizard's motto follows as the second sentence.
3. The note of section 1.
4. **The problem first:** the copies of `appsettings` per customer and environment, the secrets in pipelines, and nobody who can say what one customer gets and why. Then what 2S does about it, in three or four bullets that link the concept pages (one catalog, configuration stored once and merged, secrets with protection levels, read the same way by services, pipelines, people and AI assistants).
5. **How you use it:** the hosted platform at `app.2s.42for.net` (EU, free while pricing takes shape) or your own deployment from the repository (open source, MIT); the admin UI, `sform`, the SDKs and the MCP server.
6. **The parts of 2S:** Storyteller is the part that runs; Supervisor and a scheduler are ideas, with a link to the road map. The modulith info box moves here, after the reader knows what 2S is, as background for the words *ecosystem* and *satellite* that the overview uses.
7. "See it first?" links the live demo, the exhibition.
8. "The annotation guide" and "For developers" stay as they are.

### 3. The overview

- The red box becomes the note.
- `## Supervisor <Badge type="info" text="idea" />` and `## Scheduler & Initiator <Badge type="info" text="idea" />`, each opening with one sentence that nothing of it runs yet and that the section describes the idea; the texts move to the conditional ("would", "should"). The tip with the "under the development" badge becomes part of the supervisor's idea, without a badge.
- The scheduler's section says that units are already part of the model and can be named, documented and configured per customer today.

### 4. The live demo is the exhibition

`platform/live-demo.md`, title `# Live demo: the exhibition`:

1. **What it is**, in the wizard's words: Fourth Wall Software, a fictional software house, and its customers Acme Corp and Globex; you join as a Reader, read-only, free.
2. **Get in**, three steps: open `https://app.2s.42for.net` and sign up; in the onboarding, check **Show me the exhibition** at the step **Exhibition**, and choose **Continue with the exhibition only** in the last step to look around before you create an organization of your own; with an account already, **Join the exhibition** on Organizations. Leaving is **Leave project** on the project's Settings. A link to the admin UI page for the rest.
3. **What you will find:** the cast as a table, the seven type names of the project with what each one is in the story (Company, Department, Solution, Application, AppUsage, Job, JobInstance), and the numbers (30 annotations, 30 configurations, 11 schemas, 3 templates, 20 key/value pairs).
4. **Things to try**, each with the screen and the address under `/fourth-wall/toons-and-tyrants/default/`: the tree by company, the graph, the composition of `exe.acme.cad.anvil-logistics` (the gravity paradox), the resolved configuration of `exe.globex.social.doomsday-ux` (the countdown that is always seven days away), a label filter such as `hazardous`, and the templates gated per company; and the same with `sform` for those who have it.
5. **What a Reader does not see:** secret values (a secret stays a binding), members, machines and audits; and, honestly, that the exhibition's owner sees the visitors in its member list.
6. **Three pictures** in `docs/42for.net/platform/images/`:
   - `exhibition-join.png`: the wizard's step **Exhibition**, from the admin UI's visual test baseline (its texts are the wizard's, the same as in production);
   - `exhibition-tree.png` and `exhibition-graph.png`: the tree and the graph of the exhibit, taken from the admin UI's mock with the data set `exhibit` loaded into a project `fourth-wall` / `toons-and-tyrants` (its annotations and project settings, the same files the production seed used), as a Reader. If the mock cannot load them faithfully, the page uses the one picture that is faithful and the review says why.
7. **Next:** create your own organization, and the quick start of the developer guide.

The introduction, the overview and the road map link the live demo.

### 5. The road map

`platform/road-map.md`, without version numbers, in three sections. Nothing listed as next or as an idea exists today.

- **What exists** (grouped: the catalog, configuration, secrets, access, tools, for developers, hosting), each line true on `main` today: seven annotation types with labels, validity windows, history, soft delete and restore; views and comparing them; project settings with own type names, colors and icons; configuration inherited along the annotations, with templates (JSON-e), schemas, bindings, versions, diff, restore and the composition of every value; key/value pairs and secrets with protection levels up to keys you hold yourself; organizations, projects, roles and invitations; machines with API keys, client credentials, certificates and federated tokens; an append-only access audit; the admin UI, `sform`, the GitHub Action and the MCP server; the .NET configuration provider, Hosting, the Aspire integration, the configuration formats, the C# and TypeScript SDKs and the conformance suite; export and import of a view; the hosted platform in the EU and the exhibition.
- **What is next:** the first prerelease of the packages and of `sform` on nuget.org and npm; the agreements and the sub-processor list online, and pages on cloud hosting, security, machine authentication and self-hosting; plans and limits per organization (measured first, with a generous free tier, based on usage, not seats); secrets for machines on the hosted platform without a change of the policy; AI apps that may write when a person allows it; `sform` without .NET (standalone builds, an npm package, `sform run`); a load test and a fair share of the hosted platform's throughput per organization; a playground with the apps of the exhibition; configuration loaders for Node.js and Python.
- **Only an idea:** the supervisor (health, events, notifications, AI that spots anomalies), the scheduler that runs units, webhooks and change events, pushed refresh, approvals for protected views, other value stores and resolvers, OpenTelemetry tags, bridges to feature flag libraries, loaders for more languages, prices and payment.

No Linear ids on the public page.

### 6. Smaller fixes for the same story

- `cli/sform.md:7`: "to interact with the **2S** platform, consisting of a storyteller, supervisor, and scheduler" becomes "to interact with the 2S Platform".
- `platform/using-the-platform.md:3`: Supervisor and a scheduler are ideas on the road map.
- `platform/annotations.md:85`: a scheduler that fires units is an idea on the road map.

### 7. Wording

The pages use the wizard's terms: "the 2S Platform", "the exhibition", "Fourth Wall Software", "Acme Corp and Globex", "Reader", "read-only", "free to use while we shape its pricing", "the EU (Sweden)", and the labels of the buttons as the UI shows them (**Show me the exhibition**, **Continue with the exhibition only**, **Join the exhibition**, **Leave project**).

### 8. Out of scope, for the review to list

- The developer guide's "Every package is on nuget.org" (424-330 makes it true).
- The placeholder commands `sform supervisor` and `sform scheduler`, which print "will be implemented in version 1.0" and "1.1" (code and the CLI test case `ACC-TLS-04`).
- `docs/Platform/Storyteller/data-sets.md`, which still names the production exhibition `exhibition` / `exhibition`.
- The four pages the wizard links (424-274), the legal pages (424-331), the `tse` view of the exhibition (an open pull request), the progress badges of Crumble and Codedoc, and the VitePress sample page in `toRemove/`.

### 9. Verification

- `npx vitepress build` in `docs/42for.net` passes, which fails on a dead link.
- A search of `docs/42for.net` (without `node_modules`) finds no "40% done", no `::: danger` outside `toRemove/`, and no "under development" or "under the development" on a 2S page.
- The rendered pages are checked in the browser (`vitepress preview`): the note, the badges, the pictures.
