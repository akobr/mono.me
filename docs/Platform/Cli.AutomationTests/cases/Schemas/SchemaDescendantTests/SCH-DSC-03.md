---
id: SCH-DSC-03
title: "`create` alias, `-f`, `get --version`, `versions` and `diff` with both formats"
priority: Medium
test: SchemaDescendantTests.SchemaDescendant_History
links:
  testiny: 301
role: Owner
modes: [P]
covers: [create, -f, --force, --version, versions, arg0, arg1, diff, arg0, arg1, arg2, arg3, --format, --format=json, --format=unified]
---

## Preconditions

A unit of `<rst>` with a configuration without `req`.

## Steps

1. `schema descendant create <rst> unt -i requires-req.json`
   Expected: Refused with exit 2, naming the non-complying key.
2. `schema descendant set <rst> unt -i requires-req.json -f`
   Expected: Stored as version 1.
3. `schema descendant set <rst> unt -i requires-req2.json --force` (another breaking schema)
   Expected: Stored as version 2.
4. `schema descendant set <rst> unt -i s3.json -f` (a third version)
   Expected: Stored as version 3.
5. `schema descendant get <rst> unt --version 1`
   Expected: Version 1 of the schema.
6. `schema descendant versions <rst> unt`
   Expected: Three versions.
7. `schema descendant diff <rst> unt`
   Expected: A JSON diff.
8. `schema descendant diff <rst> unt 3 1 --format unified`
   Expected: A unified diff.
9. `schema descendant diff <rst> unt 2 1 --format json`
   Expected: A JSON diff.
