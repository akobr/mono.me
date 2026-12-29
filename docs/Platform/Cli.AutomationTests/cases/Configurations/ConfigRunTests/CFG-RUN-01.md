---
id: CFG-RUN-01
title: "`run` starts the command with the resolved values, passes its input, output and exit code on, and writes no value to a file"
priority: High
test: ConfigRunTests.Run_StartsTheCommand_WithTheResolvedValues
links:
  testiny: 578
role: Secrets
modes: []
covers: [run, arg0]
---

## Preconditions

A secret `<s>` (`kv set <s> <secret value> --secret`) and a configuration of `<rst>` with `plain=<v>`, `db.port=5432` and `token=@<s>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`), its other arguments and its input (`--input`), writes a text to the standard error (`--error`) and ends with a code (`--exit`).

## Steps

1. `run <rst> -- <probe> --env PLAIN --env DB__PORT --env TOKEN --input --error "a word of the command" --exit 7 first "a \"quoted\" word"`, with `typed line` on the standard input
   Expected: Exit 7. The standard output is the probe's line alone, with PLAIN `<v>`, DB__PORT `5432` and TOKEN `<secret value>`, the two arguments as they are and the input. The standard error has the probe's text, and neither `<v>` nor the secret value.
2. Search the files of the working directory and of `SFORM_HOME` for the values
   Expected: No file has `<v>` or the secret value.
