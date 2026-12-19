---
id: SCH-DSC-05
title: "`delete` and `remove`"
priority: Low
test: SchemaDescendantTests.SchemaDescendant_Delete
links:
  testiny: 303
role: Owner
modes: [P]
covers: [delete, remove, arg0, arg1]
---

## Preconditions

Descendant schemas of `unt` and `usg` under `<rst>`.

## Steps

1. `schema descendant delete <rst> unt`
   Expected: The descendant schema of `unt` is deleted.
2. `schema descendant remove <rst> usg`
   Expected: The descendant schema of `usg` is deleted.
3. `schema descendant get <rst> unt`; `schema descendant versions <rst> unt`
   Expected: No current schema; the history is kept.
