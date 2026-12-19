---
id: SCH-ANN-02
title: "`create` alias, `-f` for configurations that break it"
priority: Medium
test: SchemaAnnotationTests.SchemaAnnotation_Breaking_NeedsForce
links:
  testiny: 280
role: Owner
modes: [P]
covers: [create, -f, --force]
---

## Preconditions

A configuration of `<rst>` without `req`.

## Steps

1. `schema annotation create <rst> -i requires-req.json`
   Expected: Refused with exit 2, naming the non-complying key.
2. `schema annotation create <rst> -i requires-req.json -f`
   Expected: Stored with a warning.
3. `schema annotation create <rst> -i requires-req2.json --force`, another schema the configuration breaks (the same file again stores no new version: the API returns the stored one)
   Expected: Stored with a warning, as a new version.
