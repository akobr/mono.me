# The View tse of the Exhibit Data Set

## Overview

This review covers the whole spec [The View tse of the Exhibit Data Set](../2026-11-30%20The%20View%20tse%20of%20the%20Exhibit%20Data%20Set.md). The demo project `fourth-wall` / `toons-and-tyrants` gets a second view, `tse` ("Top Secret Experimentation and testing environments."), as the new built-in set `exhibit-tse` of DbCreator: a slice of the exhibit with the Solutions CAD and Social, their Applications and the two Companies, small differences in annotations and configurations for the admin UI's comparison of views, and a key/value store of its own with other values. No code of DbCreator changed; the set, its tests and the docs did.

## What Was Done

### 1. A set of its own

`src/Platform/Storyteller/DbCreator/src/data-sets/exhibit-tse/set.json`: `Name` `exhibit-tse`, `Version` 1, target `fourth-wall` / `toons-and-tyrants` / `tse`, the `ViewDescription` as asked, no `DependsOn`, no `ProjectDescription`, no `project-settings.json`. `README.md` (an ignored file) lists every difference and the commands.

### 2. The slice

The annotations and configurations of `sbt.acme`, `sbt.globex`, `rst.cad`, `rst.social`, `usg.acme.cad` and `usg.globex.social`, the schemas `rst`, `sbt`, `rst.cad`, `rst.social` and `usg.globex.social`, and the template `usg`, copied from `exhibit` under the same file names, then changed.

### 3. The differences

- **Annotations:** `sbt.acme` and `rst.social` unchanged. `sbt.globex`: `doomsdayReadiness` `DEFCON 1`, `takeoverTarget` `West Coast (pilot)`. `rst.cad`: the label `experimental`, the value `labBudget`. `usg.acme.cad`: a sentence more in the description, the label `beta`, version `12.0.0-beta.3`, codename `Thinner Air`. `usg.globex.social`: the title "ScorpioSlack (Insider Preview)", the label `beta`, version `8.0.0-rc.1`, codename `Stinger Ray`, `ExpiresAt` 2027-03-31 in `America/Chicago`.
- **Configurations:** `sbt.acme` and `sbt.globex` unchanged. `rst.cad`: support tier `bronze`, SLA 480 minutes and 95 %, sample rate 1, the feature `experimental-physics`, gravity `1.62`, 64 render samples, 3 editors. `rst.social`: retention 7 days, GIF rating `pg-13`, the channel `#lab-results`, the status `in-the-lab`, the feature `self-destructing-messages`. `usg.acme.cad`: gravity `-9.81`, `physics.gravity` `reversed`, the format `holo-blueprint`, the part `antigravity-boots`, the feature `anti-gravity`. `usg.globex.social`: the channel `#tse-war-room`, other favourite GIFs, the reaction 🧪, and the countdown `$fromNow` "3 days" with its message.
- The schemas and the template are unchanged; the seed checks every configuration against them.

### 4. The pairs of the view

`key-values.json`: the 13 keys that the six configurations and the template bind, all `Public` with `text/plain`, ordered by key; 11 have other values than in `default` (`acme.portal.host` and `globex.hammock.vendorsUrl` keep theirs). The set needs no vault.

### 5. Tests and docs

- `DbCreator/test/DataSets/BuiltInSetsTests.cs`: `ExhibitTse_IsTheViewTseOfTheExhibit_WithThePairsItBinds` (the target and the view's description, no lines and no project settings, one ignored file, the six keys, file names shared with `exhibit`, 13 public pairs equal to the keys the documents bind, 11 of them different). A helper `BoundKeys` finds the keys of `@key`, `@(key, public|secret)`, `@public(key)` and `@secret(key)`, also inside interpolations and in an envelope's `$definition`.
- `DbCreator/testint/BuiltInSetsTests.cs`: `ExhibitTse_SeedsTheViewTse_NextToTheExhibit` seeds `exhibit`, then `exhibit-tse` into the same organization, checks the outcomes (documents created with the README ignored, 13 pairs, no project settings), resolved reads that differ between `default` and `tse` (the license server, the workspace, the audit trail of the template, the status page, the gravity, the GIF rating) and the project settings left at version 1.
  - **Deviation:** the two seeds share one owner. A seed into an existing project needs its owner to be an Administrator or Owner of it, and the test helper gave every seed a new owner; it now keeps an owner the request names.
- `docs/Platform/Storyteller/data-sets.md`: a row of the table, a section `exhibit-tse`, and a line in the exhibition part of `exhibit`. The `README.md` of `exhibit` points to the new set. `CLAUDE.md` lists the set.

### Test results

- `dotnet test --project src/Platform/Storyteller/DbCreator/test`: 221 passed.
- `STORYTELLER_TESTS_USE_CONTAINER=true dotnet test --project src/Platform/Storyteller/DbCreator/testint`: 36 passed (vNext emulator, Lowkey Vault).
- Not run: the comparison in the admin UI against a seeded project, and the full solution.
