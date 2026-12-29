---
id: CFG-RUN-04
title: "A configuration with a reserved name or an unresolved binding starts nothing"
priority: Medium
test: ConfigRunTests.Run_RefusedConfiguration_StartsNothing
links:
  testiny: 581
role: Secrets
modes: []
covers: [run, --prefix]
---

## Preconditions

A configuration of `<rst>` with `NODE_OPTIONS=<v>`, and one of `<rst2>` with `token=@<missing key>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`).

## Steps

1. `run <rst> -- <probe> --env NODE_OPTIONS`
   Expected: Exit 2. The standard error says that the name is never set, with NODE_OPTIONS ($.NODE_OPTIONS) and `--prefix`, and not `<v>`; the probe does not start.
2. `run <rst> --prefix APP_ -- <probe> --env APP_NODE_OPTIONS --env NODE_OPTIONS`
   Expected: Exit 0. APP_NODE_OPTIONS is `<v>`, and NODE_OPTIONS is not set.
3. `run <rst2> -- <probe> --env TOKEN`
   Expected: Exit 2 and "These values are binding expressions that were not resolved: $.token." on the standard error; the probe does not start.
