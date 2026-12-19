---
id: SCH-DEF-05
title: "A type code outside rst, unt, sbt, usg, cnt, exe, uxe fails with exit 2"
priority: Low
test: SchemaDefinitionTests.Schema_InvalidTypeCode_Fails
links:
  testiny: 328
role: Reader
modes: []
covers: [arg0]
---

## Preconditions

A pool user signed in in their own `SFORM_HOME` (mode U); the steps run as a Reader in `<reader project>` of `Target:RoleProjects`.

## Steps

1. `schema type get abc`
   Expected: Exit 2, "Please specify a valid annotation type code." and "Known codes: …".
