---
id: SCH-TYP-02
title: "`schema type create` is an alias, and a schema the configurations break fails without `-f`"
priority: Medium
test: SchemaTypeTests.SchemaType_Breaking_NeedsForce
links:
  testiny: 264
role: Owner
modes: [P]
covers: [create, -f, --force]
---

## Preconditions

A `unt` configuration without `req`.

## Steps

1. `schema type create unt -i requires-req.json`
   Expected: Refused with exit 2, listing the non-complying keys.
2. `schema type create unt -i requires-req.json -f`
   Expected: Stored with a warning.
3. `schema type create unt -i requires-req2.json --force`, another schema the configuration breaks (the same file again stores no new version: the API returns the stored one)
   Expected: Stored with a warning, as a new version.
