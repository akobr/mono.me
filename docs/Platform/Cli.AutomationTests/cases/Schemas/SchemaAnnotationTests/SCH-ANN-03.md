---
id: SCH-ANN-03
title: "`get --version`, `versions` and `diff` with both formats"
priority: Medium
test: SchemaAnnotationTests.SchemaAnnotation_History
links:
  testiny: 282
role: Owner
modes: [P]
covers: [--version, versions, arg0, diff, arg0, arg1, arg2, --format, --format=json, --format=unified]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. Store three versions of the annotation schema of `<rst>` (`schema annotation set <rst> -i …`)
   Expected: The schema of `<rst>` is at version 3.
2. `schema annotation get <rst> --version 1`
   Expected: Version 1 of the schema.
3. `schema annotation versions <rst>`
   Expected: 3 versions.
4. `schema annotation diff <rst>`
   Expected: A JSON diff.
5. `schema annotation diff <rst> 3 1 --format unified`
   Expected: A unified diff.
6. `schema annotation diff <rst> 2 1 --format json`
   Expected: A JSON diff.
