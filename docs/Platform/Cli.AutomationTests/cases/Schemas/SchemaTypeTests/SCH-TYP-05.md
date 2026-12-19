---
id: SCH-TYP-05
title: "`schema type delete` (and `remove`) deletes it"
priority: Medium
test: SchemaTypeTests.SchemaType_Delete
links:
  testiny: 267
role: Owner
modes: [P]
covers: [delete, remove, arg0]
---

## Preconditions

Type schemas of `unt` and `sbt`.

## Steps

1. `schema type delete unt`
   Expected: "The schema for … has been deleted."
2. `schema type remove sbt`
   Expected: "The schema for … has been deleted."
3. `schema type get unt`; `schema type versions unt`
   Expected: `get` reports no schema; `versions` still lists the history.
