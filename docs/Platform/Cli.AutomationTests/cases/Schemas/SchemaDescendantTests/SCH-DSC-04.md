---
id: SCH-DSC-04
title: "`edit -y` with the fake editor, `-f` for a breaking change"
priority: Medium
test: SchemaDescendantTests.SchemaDescendant_Edit
links:
  testiny: 302
role: Owner
modes: [E, P]
covers: [edit, arg0, arg1, -f, --force, -y, --yes]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P). The fake editor of `editor.config.json` makes the edit (mode E).

## Steps

1. With the fake editor adding a property: `schema descendant edit <rst> unt -y`
   Expected: A new version of the schema is saved.
2. With a breaking edit of the fake editor: `schema descendant edit <rst> unt -y -f`
   Expected: A new version of the schema is saved.
3. With a breaking edit of the fake editor: `schema descendant edit <rst> unt --yes --force`
   Expected: A new version of the schema is saved.
