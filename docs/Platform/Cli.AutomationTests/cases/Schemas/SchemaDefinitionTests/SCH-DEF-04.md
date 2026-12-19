---
id: SCH-DEF-04
title: "A file that is not a valid JSON Schema fails with exit 2 and stores nothing"
priority: Low
test: SchemaDefinitionTests.Schema_InvalidFile_Fails
links:
  testiny: 327
role: Owner
modes: [P]
covers: [-i]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. `schema type set unt -i not-a-schema.json`, a JSON document that is not a valid JSON Schema (for example a `$ref` that does not resolve)
   Expected: Exit 2, "Invalid JSON Schema: …" and "Error code: InvalidSchema"; no new version.
