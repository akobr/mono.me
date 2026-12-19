---
id: SCH-CTX-01
title: "Every schema command takes its project from `--projectKey` and its view from `-v` or `--view`"
priority: Medium
test: SchemaContextTests.SchemaCommands_ContextOptions_TargetProjectAndView
links:
  testiny: 336
role: Owner
modes: [E, P]
covers: [--projectKey, -v, --view]
---

## Preconditions

`<A>` is the target project, `<B>` the disposable project with `<rst1>`, `<rst2>` and a unit `<unt1>` of `<rst1>` in `<view>`; the fake editor adds a property.

## Steps

1. `schema type set unt -i s.json --projectKey <B> --view <view>`
   `schema type set sbt -i s.json --projectKey <B> -v <view>`
   Expected: The type schemas of `unt` and `sbt` are stored in `<view>` of B.
2. `schema type get unt --projectKey <B> --view <view>`
   `schema type get sbt --projectKey <B> -v <view>`
   Expected: Each returns the schema stored in `<view>` of B.
3. `schema type edit unt -y --projectKey <B> --view <view>`
   `schema type edit sbt -y --projectKey <B> -v <view>`
   Expected: The editor's change is saved as a new version in `<view>` of B.
4. `schema type versions unt --projectKey <B> --view <view>`
   `schema type versions sbt --projectKey <B> -v <view>`
   Expected: Two versions each in `<view>` of B.
5. `schema type diff unt --projectKey <B> --view <view>`
   `schema type diff sbt --projectKey <B> -v <view>`
   Expected: The diff of the versions in `<view>` of B.
6. `schema annotation set <rst1> -i s.json --projectKey <B> --view <view>`
   `schema annotation set <rst2> -i s.json --projectKey <B> -v <view>`
   Expected: The annotation schemas of `<rst1>` and `<rst2>` are stored in `<view>` of B.
7. `schema annotation get <rst1> --projectKey <B> --view <view>`
   `schema annotation get <rst2> --projectKey <B> -v <view>`
   Expected: Each returns the schema stored in `<view>` of B.
8. `schema annotation edit <rst1> -y --projectKey <B> --view <view>`
   `schema annotation edit <rst2> -y --projectKey <B> -v <view>`
   Expected: The editor's change is saved as a new version in `<view>` of B.
9. `schema annotation versions <rst1> --projectKey <B> --view <view>`
   `schema annotation versions <rst2> --projectKey <B> -v <view>`
   Expected: Two versions each in `<view>` of B.
10. `schema annotation diff <rst1> --projectKey <B> --view <view>`
    `schema annotation diff <rst2> --projectKey <B> -v <view>`
    Expected: The diff of the versions in `<view>` of B.
11. `schema descendant set <rst1> unt -i s.json --projectKey <B> --view <view>`
    `schema descendant set <rst1> usg -i s.json --projectKey <B> -v <view>`
    Expected: The descendant schemas of `unt` and `usg` below `<rst1>` are stored in `<view>` of B.
12. `schema descendant get <rst1> unt --projectKey <B> --view <view>`
    `schema descendant get <rst1> usg --projectKey <B> -v <view>`
    Expected: Each returns the schema stored in `<view>` of B.
13. `schema descendant edit <rst1> unt -y --projectKey <B> --view <view>`
    `schema descendant edit <rst1> usg -y --projectKey <B> -v <view>`
    Expected: The editor's change is saved as a new version in `<view>` of B.
14. `schema descendant versions <rst1> unt --projectKey <B> --view <view>`
    `schema descendant versions <rst1> usg --projectKey <B> -v <view>`
    Expected: Two versions each in `<view>` of B.
15. `schema descendant diff <rst1> unt --projectKey <B> --view <view>`
    `schema descendant diff <rst1> usg --projectKey <B> -v <view>`
    Expected: The diff of the versions in `<view>` of B.
16. `schema definition <unt1> --projectKey <B> --view <view>`
    `schema definition <unt1> --projectKey <B> -v <view>`
    Expected: The definition of `<unt1>` combines the schemas of `<view>` of B.
17. `schema type restore unt --version 1 -f --projectKey <B> --view <view>`
    `schema type restore sbt --version 1 --force --projectKey <B> -v <view>`
    Expected: "Restored v1 of the schema for 'unt' as v3." and "Restored v1 of the schema for 'sbt' as v3." in `<view>` of B (no configuration there breaks version 1, so `-f` and `--force` change nothing).
18. `schema annotation restore <rst1> --version 1 --projectKey <B> --view <view>`
    `schema annotation restore <rst2> --version 1 --projectKey <B> -v <view>`
    Expected: Each prints "Restored v1 of the schema for '`<rst>`' as v3." for its schema in `<view>` of B.
19. `schema descendant restore <rst1> unt --version 1 --projectKey <B> --view <view>`
    `schema descendant restore <rst1> usg --version 1 --projectKey <B> -v <view>`
    Expected: Each prints "Restored v1 of the schema for '`<type>`' under '`<rst1>`' as v3." for its schema in `<view>` of B.
20. `schema type delete unt --projectKey <B> --view <view>`
    `schema type delete sbt --projectKey <B> -v <view>`
    Expected: The type schemas in `<view>` of B are deleted.
21. `schema annotation delete <rst1> --projectKey <B> --view <view>`
    `schema annotation delete <rst2> --projectKey <B> -v <view>`
    Expected: The annotation schemas in `<view>` of B are deleted.
22. `schema descendant delete <rst1> unt --projectKey <B> --view <view>`
    `schema descendant delete <rst1> usg --projectKey <B> -v <view>`
    Expected: The descendant schemas in `<view>` of B are deleted.
23. Check the schemas of A and of the view `default` of B
    Expected: A and the view `default` of B get no schema from these steps.
