---
id: SCH-DEF-02
title: "A Reader reads schemas, and a Reader's `schema type set` is refused"
priority: High
test: SchemaDefinitionTests.Schema_ReaderRights
links:
  testiny: 325
role: Reader
modes: []
covers: [get, set]
---

## Preconditions

A pool user signed in in their own `SFORM_HOME` (mode U); the steps run as a Reader in `<reader project>` of `Target:RoleProjects`.

## Steps

1. As a Reader: `schema type get unt`
   Expected: The get works.
2. As a Reader: `schema type set unt -i s.json`
   Expected: Refused with the server's message and "Error code: AccessDenied"; ends with exit 44.
