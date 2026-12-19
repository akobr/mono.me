---
id: SCH-ANN-01
title: "`schema annotation set` and `get` for one annotation"
priority: High
test: SchemaAnnotationTests.SchemaAnnotation_SetGet
links:
  testiny: 277
role: Owner
modes: [P]
covers: [annotation, set, arg0, -i, --import, get, arg0]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. `schema annotation set <rst> -i s.json`
   Expected: The annotation schema of `<rst>` from s.json is stored.
2. `schema annotation set <rst> --import s2.json`
   Expected: The annotation schema of `<rst>` from s2.json is stored.
3. `schema annotation get <rst>`
   Expected: The stored schema equals s2.json.
4. Save a configuration of another responsibility that breaks the schema
   Expected: It still saves: the schema applies to `<rst>` only.
