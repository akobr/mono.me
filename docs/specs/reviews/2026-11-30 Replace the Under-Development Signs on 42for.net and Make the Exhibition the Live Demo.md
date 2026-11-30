# Replace the Under-Development Signs on 42for.net and Make the Exhibition the Live Demo

## Overview

This review covers [Replace the Under-Development Signs on 42for.net and Make the Exhibition the Live Demo](../2026-11-30%20Replace%20the%20Under-Development%20Signs%20on%2042for.net%20and%20Make%20the%20Exhibition%20the%20Live%20Demo.md) (Linear 424-338), delivered in one go on the branch `feat/424-338`. The "40% done" badge and the four red "under development" boxes are gone. One early-access note, a partial included where the boxes were, says what works and what has no SLA. The introduction starts with the audience and the problem. The overview and the road map call the supervisor and the scheduler ideas. The road map lists what exists, what is next and what is only an idea. The live demo page is the way into the exhibition, with three pictures. Commits: `b2da86d30` (the spec), `8af2258f6` (the note, the introduction, the overview and the road map), `96ef7abc4` (the live demo and its pictures) and `2db36e470` (the fixes from the review in section 9).

## What Was Done

### 1. One early-access note

`docs/42for.net/platform/parts/early-access.md` holds an `::: info Early access` box: the hosted platform runs in the EU (Sweden) and is free to use while we shape its pricing; **What works** (the catalog, configuration with templates and schemas, key/value pairs and secrets, the admin UI, `sform`, the GitHub Action, the MCP server and the libraries for .NET and TypeScript, each linked); **What has no SLA yet** (the hosted platform: one region, no promise of availability, response times or support hours), with the advice that an Owner or Administrator can export a view, and its key/value pairs on their own, to keep a copy; and links to the road map and the live demo. Its links are absolute, so they resolve from every including page.

`introduction.md` and `overview.md` include it with `<!--@include: ./parts/early-access.md-->`, `cli/sform.md` and `cli/github-action.md` with `../platform/parts/early-access.md`. `.vitepress/config.mjs` sets `srcExclude: ['**/parts/**']`, so the partial renders no page of its own (checked: the build has no `platform/parts/`).

Deviation: the spec's third point said "the newest packages arrive as prereleases". The note leaves the packages out. The CLI pages say how old the published `sform` is, the developer guide says the packages are published, and the road map lists current packages as next; a fourth statement in the note would have to agree with all three. The review in section 9 confirmed that the road map's wording needed care.

### 2. The introduction

As planned: the title `Introduction to the 2S Platform` without a badge; the audience sentence in bold ("…keeps the configuration and secrets of all your applications in one catalog that knows your customers, made for small teams that build with AI and for B2B teams whose product is set up a little differently for every customer."); the wizard's motto in italics; the note; **The problem it solves** (the `appsettings.json` story and four bullets that link annotations and configuration); **How you use it** (sign up at `app.2s.42for.net`, the wizard's own scope of EU residency, free while we shape the pricing, or run it yourself from GitHub; then the tools); **See it first** (the live demo); **Storyteller, and what may come beside it** (the supervisor and the scheduler as ideas, the modulith box moved here with the words *ecosystem* and *satellite*, and the old transparency tip, rewritten); then the unchanged **The annotation guide** and **For developers**.

Deviations from the first draft, from the review: the residency sentence uses the wizard's scope ("All customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden)") and points to the onboarding's list of sub-processors, instead of "your data stays in the EU"; and "open source under the MIT license" became "the source is on GitHub", because the repository has no `LICENSE` file yet (424-337).

### 3. The overview

The red box is the note. `## Supervisor <Badge type="info" text="idea" />` and `## Scheduler & Initiator <Badge type="info" text="idea" />` each start with a sentence that nothing of it runs yet, and the texts are in the conditional. The AI anomaly tip with the "under the development" badge became the last sentence of the supervisor's idea. The scheduler's section says that units and units of execution are part of the model today (link `annotations#unit`). The intro line names Storyteller as the part that runs.

From the review: the tip's "modeled to handle hundreds of thousands of annotations and serve them blazingly fast" became "The model sets no limit on the number of annotations. How far the hosted platform goes has not been measured yet; a load test is on the road map.", and the subject tooltip lost "The 2S platform is performance enough to use millions of end-customers as subjects."

### 4. The live demo is the exhibition

`platform/live-demo.md`, `# Live demo: the exhibition`, with the sections of the spec: what it is (in the wizard's words), **Get in** (three steps with the labels **Show me the exhibition** and **Continue with the exhibition only**, **Join the exhibition** and **Leave project** for later), **What you will find** (the two companies, a table of the seven type names with the annotation and their part in the story, the numbers 30/30/11/3/20), **Things to try** (the tree with **By subject** and **By responsibility**, the graph, the gravity paradox in the composition of `exe.acme.cad.anvil-logistics`, the countdown of `exe.globex.social.doomsday-ux`, the JSON Logic priority of `exe.acme.crm.rocket-skates`, the templates gated per company, `label:schema-validated`), **What a Reader doesn't see** (secret values with the escrow PIN as the example, members, invitations, machines, audits; and that the owner sees every visitor in the member list) and **Next**. Each "thing to try" links its address on `app.2s.42for.net`, which works once the visitor has joined.

The page names four solutions (CRM, HR, CAD and Social), as the data set has them; the wizard names three.

**The pictures**, all 1440×900, light, in `docs/42for.net/platform/images/`:

- `exhibition-join.png` (71 KB): the onboarding step **Exhibition**, captured from the admin UI in its mock mode (`/onboarding?step=exhibition&mock-scenario=new-user`). Its texts are the wizard's, the same as in production; the greeting names the mock user Ada Lovelace.
- `exhibition-tree.png` (272 KB) and `exhibition-graph.png` (115 KB): the tree (**By subject**, expanded) and the graph (the **Radial** layout, which reads better with 30 nodes than the default **Layered**) of `fourth-wall` / `toons-and-tyrants` / `default`. The admin UI ran in its mock mode (`vite --mode e2e`, `VITE_MOCK_DATASET=default`, `VITE_ENVIRONMENT_NAME=production` as in production, so the sidebar shows **production**). A Playwright script outside the repository put the exhibit's 30 annotation files and its `project-settings.json` into the mock's stored data, as a project owned by another mock user and offered as the exhibition, and Ada joined it with **Join the exhibition**. So both pictures show a Reader's view, with the lock badges in the sidebar and no create buttons. Nothing was changed in the DOM. The mock evaluates no JSON-e, so no picture shows a resolved configuration.

Deviation: the spec planned a **With sform** block of commands. It was dropped after the review (section 9): the `sform` on nuget.org is a 2024 build that cannot reach the hosted platform, and one packed from the repository talks to a local API and the AuthKit staging client unless two variables are set, which no page explains yet.

### 5. The road map

`platform/road-map.md` has no versions. **What exists** is grouped as planned (the catalog, configuration, key/value pairs and secrets, access, tools, for developers, hosting). **What is next**: current packages on nuget.org and npm, the documents of the hosted platform, plans and limits, a fair share and a load test, secrets for machines on the hosted platform, AI apps that may write, `sform` without .NET, a configuration loader for Node.js, and a playground for the exhibition (424-361). **Only an idea**: the supervisor, the scheduler, change events, webhooks and pushed refresh, approvals, more value stores and resolvers, OpenTelemetry tags and feature flag bridges, loaders for Python, Rust, Go and Java, prices and payment. No Linear ids.

From the review: machines list the hosted platform's kinds (API keys and federated tokens; certificates and client credentials are not configured there); sign-in names what each client supports (the admin UI signs in with AuthKit only, `sform` with AuthKit or Entra ID); schemas "refuse a write that does not comply, unless it is forced"; the package item says the first prerelease of the .NET libraries and new prereleases of `sform` and the TypeScript SDK, whose versions there date from 2024; the source on GitHub without a license claim.

### 6. Smaller fixes for the same story

As planned: `cli/sform.md` no longer says "consisting of a storyteller, supervisor, and scheduler"; `using-the-platform.md` and `annotations.md` call the supervisor and the scheduler ideas.

Beyond the spec, from the review: the developer guide's MCP page (`platform/documentation/mcp.md`) starts **Good to know** with "On the hosted platform, your assistant only reads" (every client app there gets the read tools only and no secret), because the note lists the MCP server under **What works** and links that page; and the package table of `platform/documentation/index.md` says the assistant "browses the catalog as you, and edits it where the deployment allows".

### 7. Wording

The pages use "the 2S Platform", "the exhibition", "Fourth Wall Software", "Acme Corp and Globex", "Reader", "read-only", "free to use while we shape its pricing" and "the EU (Sweden)", and the UI's labels in bold. Page titles that already said "2S platform" (overview, road map) kept them.

### 8. Out of scope, as listed in the spec, and what the review added

- The developer guide still says "Every package is on nuget.org" (`platform/documentation/index.md`, **Getting the bits**) and installs with `--prerelease`; 424-330 makes it true.
- `sform supervisor` and `sform scheduler` still print "Under the development, will be implemented in version 1.0" and "1.1" (code and the CLI case `ACC-TLS-04`).
- `docs/Platform/Storyteller/data-sets.md` still names the production exhibition `exhibition` / `exhibition`; it is `fourth-wall` / `toons-and-tyrants` since 2026-11-23.
- The four pages the wizard links (424-274), the legal pages (424-331), the `tse` view of the exhibition (an open pull request), the progress badges of Crumble and Codedoc, and the VitePress sample page in `toRemove/` (which has a `::: danger` example, not about the platform).
- New from the review, for follow-ups:
  - the wizard's security step says "A machine proves who it is with its own mTLS certificate or a federated token", while the hosted platform has certificates off and API keys as the default (`onboarding.ts`, its two tests and `admin-ui.md` line 13 change together);
  - the wizard's exhibition text names CRM, HR and CAD, not Social;
  - no page says how to point `sform` at the hosted platform (`SFORM_general__baseUrl` and the production AuthKit client); the packed `app.config.json` has the local API and the staging client;
  - "open source under the MIT license" can come back to the introduction and the road map once the root `LICENSE` file exists (424-337);
  - the 2S home page (`docs/2s.42for.net/site`) keeps its final-release claims behind `noindex`, as its README says.

### 9. Verification

- `npx vitepress build` in `docs/42for.net` passes after every commit; it fails on a dead link, and the first build of the live demo failed on the three missing pictures until they existed.
- A search of `docs/42for.net` without `node_modules` and `toRemove/` finds no "40% done", no `::: danger`, and no "under development" or "under the development".
- The rendered pages were read in `vitepress preview`: the note on the four pages, the `idea` badges, the live demo with its pictures.
- An adversarial review ran four lenses (the road map's claims against the code, the live demo against the data set and the UI, honesty and consistency, Markdown and VitePress) with one skeptic per finding: 16 of 32 findings held. All that concern the changed pages are fixed in `2db36e470`; the rest are in section 8.
