# The View tse of the Exhibit Data Set

## Problem

The demo data set `exhibit` (`fourth-wall` / `toons-and-tyrants`) has one view, `default`. The admin UI compares a key, or a selection of annotations or configurations, between two views of a project (**Compare views**, **Compare with view**, [admin UI](../../../42for.net/platform/admin-ui.md#working-with-several-views)), and every view has a key/value store of its own. With one view, the demo can show neither.

## Current State

- `src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/`: 30 annotations, 11 schemas, 3 templates, 30 configurations, `key-values.json` (20 pairs), `project-settings.json`, target `fourth-wall` / `toons-and-tyrants` / `default` ([data sets](../data-sets.md#exhibit), [its spec](2026-11-13%20Demo%20Data%20Set%20of%20Acme%20Corp%20and%20Globex.md)).
- A data set seeds **one** target: one organization, project and view ([data sets](../data-sets.md#the-target)). The sets named in one run must agree on it, and `DependsOn` seeds a dependency into the same target, whatever its manifest says.
- A seed registers a missing view other than `default` with the `ViewDescription` of the manifest.
- The comparison matches documents by key; annotations are compared by their editable members, configurations as their own or effective documents.

## Proposed Changes

### 1. A set of its own

A new built-in set `exhibit-tse` in `DbCreator/src/data-sets/exhibit-tse/`, target `fourth-wall` / `toons-and-tyrants` / `tse`, `ViewDescription` "Top Secret Experimentation and testing environments.", no `DependsOn` (a dependency on `exhibit` would seed the whole exhibit into `tse`), no `ProjectDescription` and no `project-settings.json` (the project and its settings are the exhibit's). It is seeded after `exhibit`, in a run of its own.

### 2. The slice

Only the Solutions CAD and Social and their Applications: `rst.cad`, `rst.social`, `usg.acme.cad` (LooneyCAD), `usg.globex.social` (ScorpioSlack), and the Companies `sbt.acme` and `sbt.globex` that the Applications need. Copied from `exhibit` under the same file names: the six annotations and configurations, the schemas that apply to them (`rst`, `sbt`, `rst.cad`, `rst.social`, `usg.globex.social`) and the template `usg` (Globex's `lairCompliance`, which ScorpioSlack's effective document carries). No Departments, AppUsages or Jobs.

### 3. The differences

Small and visible, the rest unchanged:

- **Annotations:** `sbt.acme` and `rst.social` identical; `sbt.globex` two values; `rst.cad` a label and a value; `usg.acme.cad` a description, a label and two values; `usg.globex.social` a title, a label, two values and an expiry with its time zone.
- **Configurations:** `sbt.acme` and `sbt.globex` identical; `rst.cad` its support, telemetry and simulation (Moon gravity); `rst.social` retention, GIF rating, a channel, a status, a feature; `usg.acme.cad` reversed gravity, a format, a part, a feature; `usg.globex.social` a channel, the favourites, a reaction and a 3-day countdown. Every configuration still passes its schemas.

### 4. The pairs of the view

`key-values.json` with exactly the 13 pairs that the six configurations and the template bind, all `Public` (no vault needed), 11 of them with other values than in `default`; without one of them an interpolation would answer `422`.

### 5. Tests and docs

- `DbCreator/test` `BuiltInSetsTests`: the target, the slice, the file names shared with `exhibit`, the pairs equal to the keys the documents bind, and the number that differ.
- `DbCreator/testint` `BuiltInSetsTests`: `exhibit`, then `exhibit-tse` into the same organization; the outcomes, resolved reads that differ between the views, and the project settings unchanged.
- `data-sets.md` (the table, a section, the exhibition), the `README.md` of both sets, `CLAUDE.md`.
