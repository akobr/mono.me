---
id: SCH-TYP-03
title: "`get --version`, `versions` and `diff` with `--format json` and `unified`"
priority: Medium
test: SchemaTypeTests.SchemaType_History
links:
  testiny: 265
role: Owner
modes: [P]
covers: [--version, versions, arg0, diff, arg0, arg1, arg2, --format, --format=json, --format=unified]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. Store three versions of the type schema of `unt` (`schema type set unt -i …`)
   Expected: The schema of `unt` is at version 3.
2. `schema type get unt --version 1`
   Expected: Version 1 of the schema.
3. `schema type versions unt`
   Expected: 3 versions.
4. `schema type diff unt`
   Expected: A JSON diff.
5. `schema type diff unt 3 1 --format unified`
   Expected: A unified diff.
6. `schema type diff unt 2 1 --format json`
   Expected: A JSON diff.
