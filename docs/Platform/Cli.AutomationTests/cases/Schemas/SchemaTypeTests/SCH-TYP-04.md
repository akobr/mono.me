---
id: SCH-TYP-04
title: "`schema type edit -y` stores the editor's change; `-f` for a breaking change"
priority: Medium
test: SchemaTypeTests.SchemaType_Edit
links:
  testiny: 266
role: Owner
modes: [E, P]
covers: [edit, arg0, -f, --force, -y, --yes]
---

## Preconditions

The leased user (an Owner of `Target:Organization`) created a disposable project with `account points create` and acts as its Owner in their own `SFORM_HOME`; the project starts with the default policies (mode P). The fake editor of `editor.config.json` makes the edit (mode E).

## Steps

1. With the fake editor adding a property: `schema type edit unt -y`
   Expected: "Schema for … has been saved (version N)."; a new version.
2. With a breaking edit of the fake editor: `schema type edit unt -y -f`
   Expected: "Schema for … has been saved (version N)."; a new version.
3. With a breaking edit of the fake editor: `schema type edit unt --yes --force`
   Expected: "Schema for … has been saved (version N)."; a new version. (Without `-y` on redirected input, see GEN-CLI-03.)
