---
id: SCH-DEF-03
title: "A machine needs Schema.Write with Configuration.Write to set a schema"
priority: Medium
test: SchemaDefinitionTests.Schema_MachineScopes
links:
  testiny: 326
role: Machine
modes: [M]
covers: [set]
---

## Preconditions

Machine credentials (`STORYTELLER_*`) with the scopes the steps name, no user state (mode M).

## Steps

1. As a `-w` machine: `schema type set unt -i s.json`
   Expected: Refused with "This operation needs the scope Schema.Write, which the machine was not created with." and "Error code: AccessDenied"; ends with exit 44.
2. As a `-w -m SchemaWrite` machine: `schema type set unt -i s.json`
   Expected: The schema is stored.
