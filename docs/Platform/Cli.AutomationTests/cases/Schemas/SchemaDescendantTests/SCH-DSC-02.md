---
id: SCH-DSC-02
title: "A type that cannot descend from the ancestor fails with InvalidKey"
priority: Medium
test: SchemaDescendantTests.SchemaDescendant_InvalidType_Fails
links:
  testiny: 300
role: Owner
modes: [P]
covers: [arg1]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P).

## Steps

1. `schema descendant set <rst> sbt -i s.json`
   Expected: A non-zero exit with InvalidKey.
