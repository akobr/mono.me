# Review Findings of Deleting Organizations, Projects and Views

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

## Overview

A final review of the whole branch of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md), after all phases, through four lenses across the layers: the contract between the API, the SDKs, sform, the admin UI and its mock; the acceptance criteria and tests of the issue; regressions for people who never delete anything; and security. A skeptic checked every finding against the code. Five were confirmed and fixed with tests (commit `28f33bfd9`, before the rebase onto `main`); four were rejected. The branch was then rebased onto `main` (the admin UI's version and release notes, 424-367), with one conflict in `docs/42for.net/platform/admin-ui.md` (both new sections kept).

## Findings

1. **`sform … purge --wait` could report "purged" during the purge** for an Owner who neither deleted the target nor asked for its purge: the purge's accounts stage removes their key before the finalize, and the deletion read then answered 404, which sform takes for a finished purge. A manager of the target now reads its deletion until the purge finalizes (`CosmosDeletionService.Reads.cs`), so a 404 means purged. `PurgeReceiptTests` reads the deletion right before the finalize batch.
2. **Views' Show deleted (and its texts) offered Restore while a purge was requested or running.** A deleted view's row (`DeletedViewRow.vue`) reads its deletion and offers Restore and Delete now only in the states that allow them, with a text per state (purge requested, started, failed).
3. **A project-only Owner could delete a project but find it nowhere to restore it**, although `GET v1/access/deletions` returns it to them. **Organizations** lists such projects under **Recently deleted projects**, and the Danger zone and the toast say where to restore it.
4. **The restore answered an organization Owner with no role in the project the project's full access point**, members included. Such a caller now gets the key and the deletion only; the project's own Owners still get the full point.
5. **A view delete through a dotted organization route value recorded a job that the purge took for superseded**, so the view was neither purged nor restorable. The service splits the project key at its first dot, as the gate does.

Rejected after verification: the purge report is given only to those who may still manage the target (as §5 and the Phase 2 review decided); restoring a purged organization answers `403` to its former Owner, whose role went with the purge (D5, D6); the automation cases need a deployed target and run by hand like every other case; buffered usage of a project without an access point is dropped, which only test data had.

A mock test that depended on the order of two deletes made in the same millisecond was made independent of it. The committed OpenAPI document equals a fresh export (apart from the build number), and the committed C# and TypeScript SDKs equal a fresh generation from it.
