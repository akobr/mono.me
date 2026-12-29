---
id: CFG-RUN-06
title: "`run` as a Contributor, who may not read secrets, starts nothing when the configuration has one"
priority: High
test: ConfigRunTests.Run_SecretAsContributor_Refused
links:
  testiny: 583
role: Owner
modes: [P]
covers: [run]
---

## Preconditions

In the disposable project, as the Owner: a secret `<s>` (`kv set <s> <secret value> --secret`) and a configuration of `<rst>` with `plain=<v>`, `db.port=5432` and `token=@<s>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`). The second user is a Contributor of the project.

## Steps

1. `run <rst> -- <probe> --env TOKEN` as the second user
   Expected: Exit 2. The standard error names $.token as not resolved and the ContributorWithSecrets role, and has neither `<v>` nor the secret value; the probe does not start.
2. `run <rst> -- <probe> --env TOKEN` as the Owner
   Expected: Exit 0. TOKEN is the secret value.
