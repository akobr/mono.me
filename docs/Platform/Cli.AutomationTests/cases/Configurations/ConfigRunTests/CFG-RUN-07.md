---
id: CFG-RUN-07
title: "A machine runs a command with its secrets, and starts nothing when the project gives it none"
priority: Medium
test: ConfigRunTests.Run_AsMachine_NeedsTheSecretsOfTheProject
links:
  testiny: 584
role: Owner
modes: [M, P]
covers: [run]
---

## Preconditions

In the disposable project, as the Owner: `account machine machine-auth -k ApiKey,Federated`; `kv policy set --secrets-for any`; a secret `<s>` (`kv set <s> <secret value> --secret`) and a configuration of `<rst>` with `plain=<v>`, `db.port=5432` and `token=@<s>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`); an API key machine with `-r --scope SecretsRead`. The API caches the policy for a minute, so a run that depends on it is repeated until it applies.

## Steps

1. `run <rst> -- <probe> --env TOKEN` as the machine
   Expected: Exit 0. TOKEN is the secret value.
2. `kv policy set --secrets-for federated` as the Owner
   Expected: Exit 0.
3. `run <rst> -- <probe> --env TOKEN` as the machine
   Expected: Exit 2 and "The API withheld the secrets of the configuration (federation-required)" on the standard error, without the secret value; the probe does not start.
