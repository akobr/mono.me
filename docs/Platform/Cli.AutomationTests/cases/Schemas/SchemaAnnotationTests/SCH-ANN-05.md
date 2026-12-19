---
id: SCH-ANN-05
title: "`delete` and `remove`"
priority: Low
test: SchemaAnnotationTests.SchemaAnnotation_Delete
links:
  testiny: 288
role: Owner
modes: [P]
covers: [delete, remove, arg0]
---

## Preconditions

Annotation schemas of `<rst>` and `<rst2>`.

## Steps

1. `schema annotation delete <rst>`
   Expected: "The schema for … has been deleted."
2. `schema annotation remove <rst2>`
   Expected: "The schema for … has been deleted."
3. `schema annotation get <rst>`; `schema annotation versions <rst>`
   Expected: `get` reports no schema; `versions` still lists the history.
