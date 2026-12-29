---
id: CFG-RUN-02
title: "`run --prefix` puts the prefix in front of every variable name, and refuses one that is no name"
priority: Medium
test: ConfigRunTests.Run_Prefix_NamesTheVariables
links:
  testiny: 579
role: Secrets
modes: []
covers: [--prefix]
---

## Preconditions

A secret `<s>` (`kv set <s> <secret value> --secret`) and a configuration of `<rst>` with `plain=<v>`, `db.port=5432` and `token=@<s>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`).

## Steps

1. `run <rst> --prefix APP_ -- <probe> --env APP_PLAIN --env APP_TOKEN --env PLAIN --env TOKEN`
   Expected: Exit 0. APP_PLAIN is `<v>` and APP_TOKEN the secret value; PLAIN and TOKEN are not set.
2. `run <rst> --prefix 1- -- <probe>`
   Expected: Exit 2 and "--prefix must start with an ASCII letter …" on the standard error; the probe does not start.
