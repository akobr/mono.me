---
id: SCH-TYP-01
title: "`schema type set -i` stores a type schema, and `schema type get` returns it"
priority: High
test: SchemaTypeTests.SchemaType_SetGet
links:
  testiny: 247
role: Owner
modes: [P]
covers: [schema, type, set, arg0, -i, --import, get, arg0]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. `story schema type set unt -i s.json`
   Expected: The type schema of `unt` from s.json is stored.
2. `story schema type set unt --import s2.json`
   Expected: The type schema of `unt` from s2.json is stored.
3. `schema type get unt`
   Expected: The stored schema equals s2.json.
