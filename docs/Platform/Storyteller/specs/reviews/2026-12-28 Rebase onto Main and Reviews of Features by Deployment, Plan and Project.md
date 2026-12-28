# Rebase onto Main and Reviews of Features by Deployment, Plan and Project (424-458)

## Overview

The branch of [2026-12-27 Features by Deployment, Plan and Project.md](<../2026-12-27 Features by Deployment, Plan and Project.md>) was rebased onto `main` at `10ff91575`, 149 commits after its old base. The largest change of `main` for it is the deletion of organizations, projects and views (424-390). The reviews of pull request #295 were then checked again on the rebased code: 24 inline comments and two more findings of CodeRabbit, and 15 findings of Grok. An independent review of the rebased diff looked for places where both sides fit in the text but not in the meaning.

The first review of the branch is [2026-12-27 Features by Deployment, Plan and Project.md](<2026-12-27 Features by Deployment, Plan and Project.md>).

## What Was Done

### 1. The conflicts

- **The key/value service and the machine access checks.** `main`'s checks of a deleted target come first, then the deployment (`IDeploymentAvailability`), the plan and the policy of the project.
- **`sform`** joins the hints of both sides, for a deleted target (`DeletionErrors`) and for a refused feature (`FeatureRefusal`).
- **The access audit** has the actions of both sides, and `AccessPoint.CreatedAt` exists once. Both branches had added it.
- **The conformance suite** is `1.4.0`: the vectors of the two feature codes on top of `main`'s `1.3.0`.
- **OpenAPI and the SDKs.** The document is `0.10.110`, exported from the rebased API, and both SDKs are generated from it. The branch's own `0.10.91` is gone, with the commit that generated it.
- **Bicep and the runbook** have the parameters and the rollback notes of both sides.
- **The mock of the admin UI** takes the storage key `2s-admin:mock-db:7`, above both sides.

### 2. Organization types and plans next to a deletion

- **A deleted personal organization still counts** as the one of its account until it is purged, because it can be restored. The refusal says how to get on: wait for the purge, delete it for good, or restore it and switch it to a commercial one. The purge frees the account.
- **The operator's type command** refuses a deleted organization.
- **A machine of a deleted organization or project gets `401`**, whatever its plan says. The plan was asked first, so a machine whose kind had left the plan got `403 FeatureNotInPlan` for an organization that is gone. `CheckAccessAsync` asks the plan after the deleted-target gate now. `MachineAuthenticationMiddleware` reads the deletion only when the plan refuses, so a machine that works costs no extra read there.
- **The runbook**: only a build from before 424-390 drops `CreatedAt` of an organization. A build with 424-390 and without 424-458 keeps it.
- **The mock's purge** removes the plan of the organization.
- **`CreateDisposableOrganizationAsync` of the CLI suite** picks a type at the new prompt. It pressed Enter where nothing is preselected.
- **The API document** lists every reason of the `409` of a new organization or project: also a name whose purge has just ended, and a deleted organization or project.

### 3. The CodeRabbit review

Every finding that was fixed before the rebase is still fixed after it: `d13418885`, `38ee4e88e`, `92a6f09c2`, `745dfc2b2`, `a0a5dbe66`, `6cf69615a` and `528c73a76`. Two are not changed, on purpose:

- **Protecting several secrets at once** is refused as a whole when the level can't be used. The request asks for a level, the policy of the project already decided that way, and `key-values.md` says so.
- **`OldValue` in the runbook's audit query.** There are only two types, and a change to the same type writes no record, so the old value is always the other one.

### 4. The Grok review

The review was made at `d60ce21`. One finding is a defect:

- **The same name twice in a plan document** (I6). The names are matched ignoring case, so of `"Hsm": "Included"` and `"hsm": "AddOn"` one won without a word, and a renewal written as `expiresAt` next to a stored `ExpiresAt` was ignored. `PlanJson` refuses such a document now: the plans keep their last valid state, and a subscription its last known plan (`830f6be79`).

A create without a named kind, in a project whose kinds are all turned off, answers `400 MachineAccessNotSupported` (I1). That is intended, because the request names no feature, and the API document and `authentication.md` say it now. The other 13 findings change nothing. The comment on the pull request has the reason of each.

### 5. Tests

- New: duplicate names in plan documents; the type of an organization that is deleted, restored and purged, on Cosmos DB; machines of a deleted organization outside their plan; the mock's purge.
- The tests that build their own services register a reader without deletions (`WithNoDeletions`), as `main`'s do.
- The accessibility test of the features that a project can't use is split in two, because it came close to its 30 seconds under load.

### 6. The recordings

The rebase replaced the commit of the recordings, and `main` had changed the admin UI, so the changed tests TC-157, TC-179 and TC-186 of `2SP` were recorded again, from `7b34a60`. All three passed and are published to their cases, with the same gaps in their QA reviews as before. The 20 tests that only use changed code are recorded after the merge.

## Verification

All passed on the rebased branch:

- the build of the whole solution
- the unit tests of the API in Debug (9260) and Release, Backend.Core (2028), Mcp (921), Cli (3012), DbCreator (236), the certificates (145), the federation (539), KeyValues.Azure.KeyVault (12), the C# SDK (616), the .NET provider (792) and the formats (616)
- on containers: Backend.CosmosDb in three parts (1227), DbCreator (43), Access.Certificates (120) and KeyValues.Azure.KeyVault (21), which had only been compiled before
- the TypeScript SDK (528), and the admin UI's lint, type check, unit tests (3671) and Playwright suite on the mock
- the target-free checks of the admin suite (122) and of the CLI suite (150)
- `bicep build` of the four entry points

While many suites ran at once, 9 unit tests and 10 Playwright tests of the admin UI, one self test of the CLI suite and one start of the Cosmos DB emulator ran into their time limits. Each passed when it ran alone.

Not verified:

- **Nothing ran against a real API or a deployment**, as before.
- The tests that need the classic Cosmos DB emulator were skipped here. The pull request runs them.

## Follow-ups

- **Before `main.bicep` runs in production**, the operator checks that no active machine signs in with client credentials. That was not done here.
