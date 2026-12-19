---
id: SCH-TYP-06
title: "`schema type restore --version` stores an earlier version; configurations that break it need `-f`"
priority: Medium
test: SchemaRestoreTests.Schema_Restore(type)
links:
  testiny: 491
role: Owner
modes: [P]
covers: [restore, arg0, --version, -f, --force]
---

## Preconditions

A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.

## Steps

1. `schema type restore unt --version 1`
   Expected: Refused with exit 2 and the non-complying key; no new version.
2. `schema type restore unt --version 1 -f`
   Expected: "Restored v1 of the schema for 'unt' as v3."
3. `schema type restore unt --version 3`
   Expected: "v3 is already the current version of the schema for 'unt'.", exit 42.
4. `schema type restore unt --version 2`; `schema type restore unt --version 1 --force`
   Expected: "Restored v2 of the schema for 'unt' as v4."; then "Restored v1 of the schema for 'unt' as v5."
