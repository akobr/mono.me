---
id: SCH-DSC-06
title: "`schema descendant restore --version` stores an earlier version; a configuration that breaks it needs `-f`"
priority: Medium
test: SchemaRestoreTests.Schema_Restore(descendant)
links:
  testiny: 490
role: Owner
modes: [P]
covers: [restore, arg0, arg1, --version, -f, --force]
---

## Preconditions

A descendant schema of `unt` below `<rst>` that requires `req` (v1), then one that does not (v2), then a configuration of `<unt>` without `req`.

## Steps

1. `schema descendant restore <rst> unt --version 1`
   Expected: Refused with exit 2 and the non-complying key; no new version.
2. `schema descendant restore <rst> unt --version 1 -f`
   Expected: "Restored v1 of the schema for 'unt' under '`<rst>`' as v3."
3. `schema descendant restore <rst> unt --version 3`
   Expected: "v3 is already the current version of the schema for 'unt' under '`<rst>`'.", exit 42.
4. `schema descendant restore <rst> unt --version 2`; `schema descendant restore <rst> unt --version 1 --force`
   Expected: "Restored v2 … as v4."; then "Restored v1 of the schema for 'unt' under '`<rst>`' as v5."
