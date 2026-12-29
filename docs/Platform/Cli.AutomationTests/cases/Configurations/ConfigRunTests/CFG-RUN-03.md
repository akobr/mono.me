---
id: CFG-RUN-03
title: "A variable that is set already keeps its value, unless `run --override` is given"
priority: Medium
test: ConfigRunTests.Run_VariableSetAlready_KeptUnlessOverride
links:
  testiny: 580
role: Secrets
modes: []
covers: [--override]
---

## Preconditions

A secret `<s>` (`kv set <s> <secret value> --secret`) and a configuration of `<rst>` with `plain=<v>`, `db.port=5432` and `token=@<s>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`). `PLAIN=mine` is in the environment of sform.

## Steps

1. `run <rst> -- <probe> --env PLAIN --env TOKEN`
   Expected: Exit 0. PLAIN is `mine` and TOKEN the secret value; the standard error has "Set already, and kept instead of the configuration (--override replaces them): PLAIN ($.plain)." and not `<v>`.
2. `run <rst> --override -- <probe> --env PLAIN`
   Expected: Exit 0. PLAIN is `<v>`, and nothing is said about it.
