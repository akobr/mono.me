# tHolistic: Phases 1 to 3

> **Status:** plan, before implementation. Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test). It sets the scope of the first implementation of the [tHolistic roadmap](../tholistic-plan.md#roadmap) and how it is delivered. The three phases have their own specs, which stay the source of truth for what each builds:
>
> - Phase 1: [Scenario Models as Data](2026-12-19%20Scenario%20Models%20as%20Data.md);
> - Phase 2: [Test Management Providers](2026-12-19%20Test%20Management%20Providers.md);
> - Phase 3: [tHolistic Development Guide](2026-12-19%20tHolistic%20Development%20Guide.md).

## Problem

Issue 424-432 covers the whole platform: seven phases. Only the first three have a spec, and the later ones need decisions that are not taken yet. Phase 7 also deletes a branch on `origin`, which no automated run may do on its own.

The three specs leave "Choices of this spec, open to review" that nobody has confirmed. CodeRabbit posted a Coding Plan on the issue (`2026-12-19 tHolistic.md`, a reply to its comment) that proposes other choices in places. This plan says which of them this work takes.

## Current State

- Branch `feat/424-432-tHolistic` (commit `c9605cdbf`, from `main` at `85e19d174`) has the docs of the platform: [tholistic.md](../tholistic.md), [tholistic-plan.md](../tholistic-plan.md), the prototype's pages and the three specs. No code has changed.
- The libraries are `42.Testing.UI.Automation.Abstractions`, `Runtime`, `Runtime.TUnit`, `Reporting.Testiny` and `Review.Anthropic` in `src/Libraries/Testing/`. The suites are `src/Platform/UI.Admin.AutomationTests` and `src/Platform/Cli.AutomationTests`. The specs' "Current State" sections give the files and lines each phase changes.
- No deployed target or CLI user pool is configured on this machine (the CLI suite has no user secrets). The runs against a target, and the publishing to Testiny, are left to the workflows of CI after the merge.

## Proposed Changes

### 1. Scope

This work delivers Phases 1, 2 and 3 on the branch `feat/424-432`, from `feat/424-432-tHolistic`, so that the docs commit goes to `main` with the code. One pull request.

| Phase | In this work | Left for later |
|---|---|---|
| 1. Scenario models | All of its spec | The pilot's run against a target and its Testiny run (`Platform.Cli.AutomationTests.yml`), and its recordings (`Platform.Cli.Recordings.yml`), by hand after the merge |
| 2. Test management providers | All of its spec. The pilot's 24 case files of the Schemas area are written by `TestinyCaseExport` from Testiny | A recording run of the Schemas area that publishes to Testiny and to the folder store (it needs a target); a run against a real Azure Blob container |
| 3. Development guide | All of its spec: chapters 01 to 10 and 14 to 16, chapters 11 to 13 with their sketches, `GuideExcerptTests` | Chapters 11 to 13 are finished by Phases 4 to 6 |
| 4 to 6 | Nothing | A spec each, with its decisions, before code |
| 7. Retire the prototype | Nothing | The tag, the `tHolistic/` entry of `CLAUDE.md` and the deletion of `feature/nHolistic` need the owner's go |

### 2. The open choices

Every "Choices of this spec, open to review" row of the three specs is taken as written. The pull request lists them, so the review can still turn one over before the merge.

### 3. CodeRabbit's Coding Plan

The plan was read as a second opinion. What it changes here:

| CodeRabbit's point | Taken? | How |
|---|---|---|
| Migrate every restore case of the CLI (316, 318, 409, 485–491) in the pilot | No | The pilot is the three schema restores, a decision of 2026-12-19. The other restores are not one family: they differ in their commands and steps, not only in their data. The spec's "Later" already lists the rest of the schema family |
| Keep the Testiny profiles and add repository mode next to them | Yes | As Phase 2's spec has it: no suite leaves Testiny |
| Typed models in JSON, case descriptions in markdown | Yes | Phase 1 and Phase 2 keep them apart |
| A variant's id must not depend on its position | Yes | `$name`, as Phase 1's spec has it |
| `CaseSystem`, `Recording:Destination`, a manifest as the mark of a complete set | No | The spec's names stay: `Reporting:CaseSystem`, `Recording:Store`, and the video uploaded last as the mark, as Testiny does today. One rule for both kinds of store |
| Two variants that share a case and are recorded on the same day collide in one set | Noted | In the CLI pilot every variant has its own case. In the admin suite two tests that link one case already share one set per day and commit. The plan of a run (Phase 4) or a variant's part in the set's name can change it; Phase 2's spec lists the set's name in `Abstractions`, so the change is in one place |
| The case snapshot keeps the last usable snapshot when the system cannot be read | Yes | It does today; the neutral snapshot keeps that rule |
| An unavailable credential makes the CI check of recordings say it was skipped | Yes | As today: a notice, and the check passes |
| Azure sets in the player through an export, not through the browser | Partly | The player's helper is a local process: it reads the store with a SAS or a token from the environment, and the browser never gets either. That is Phase 2's spec |
| The plan artifact, step libraries and journeys | Later | Phases 4 to 6 |
| The prototype's retirement needs an authorized maintainer | Yes | Phase 7 waits for the owner |

### 4. Order and commits

Each phase builds on the one before it. The commits, in order:

1. this plan;
2. Phase 1: the libraries, then the CLI pilot with the catalogue check and the admin suite's guard, then its docs;
3. Phase 2: the contracts and the runtime, the Testiny provider, the Azure Blob store, repository mode, the neutral tools, the player, the CLI pilot with its case files, then its docs;
4. Phase 3: `GuideExcerptTests`, then the guide and the links to it;
5. a review per phase in `specs/reviews/`, as the documentation workflow asks.

### 5. Verification

Every change is checked by runs that need no target:

- the unit tests of every library touched (`dotnet test --project <library>/test`) and of the new packages;
- `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"`;
- `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"`;
- `dotnet run --project src/Platform/Cli.AutomationTests/src -- --list-tests` for the variants;
- `npm test` in `docs/42for.net` for the player;
- `actionlint` on the workflows that change, and `Invoke-ScriptAnalyzer` on `Record-Tests.ps1`;
- the solution's build.

The runs against a target are listed in the reviews as the steps left for after the merge.
