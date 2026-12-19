---
id: SCH-DEF-01
title: "`schema definition` returns the combined schema of type, ancestor and annotation schemas"
priority: Medium
test: SchemaDefinitionTests.SchemaDefinition_CombinesSchemas
links:
  testiny: 324
role: Owner
modes: [P]
covers: [definition, arg0]
---

## Preconditions

A type schema of `unt`, a descendant schema under `<rst>` and an annotation schema of `<unt>`.

## Steps

1. `schema definition <unt>`
   Expected: One schema with the constraints of all three.
