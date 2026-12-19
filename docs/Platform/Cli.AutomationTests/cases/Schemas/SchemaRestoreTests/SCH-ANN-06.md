---
id: SCH-ANN-06
title: "`schema annotation restore --version` stores an earlier version; a configuration that breaks it needs `-f`"
priority: Medium
test: SchemaRestoreTests.Schema_Restore(annotation)
links:
  testiny: 489
role: Owner
modes: [P]
covers: [restore, arg0, --version, -f, --force]
---

## Preconditions

An annotation schema of `<rst>` that requires `req` (v1), then one that does not (v2), then a configuration of `<rst>` without `req`.

## Steps

1. `schema annotation restore <rst> --version 1`
   Expected: Refused with exit 2 and the non-complying key; no new version.
2. `schema annotation restore <rst> --version 1 -f`
   Expected: "Restored v1 of the schema for '`<rst>`' as v3."
3. `schema annotation restore <rst> --version 3`
   Expected: "v3 is already the current version of the schema for '`<rst>`'.", exit 42.
4. `schema annotation restore <rst> --version 2`; `schema annotation restore <rst> --version 1 --force`
   Expected: "Restored v2 … as v4."; then "Restored v1 of the schema for '`<rst>`' as v5."
