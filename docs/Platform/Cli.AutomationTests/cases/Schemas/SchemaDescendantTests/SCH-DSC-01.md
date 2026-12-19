---
id: SCH-DSC-01
title: "`schema descendant set` and `get` for a type below an ancestor"
priority: High
test: SchemaDescendantTests.SchemaDescendant_SetGet
links:
  testiny: 299
role: Owner
modes: [P]
covers: [descendant, set, arg0, arg1, -i, --import, get, arg0, arg1]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. `schema descendant set <rst> unt -i s.json`
   Expected: The descendant schema of `unt` below `<rst>` is stored.
2. `schema descendant set <rst> unt --import s.json`
   Expected: The descendant schema is stored from the file of `--import`.
3. `schema descendant get <rst> unt`
   Expected: The stored schema; it applies to the units below `<rst>` only.
