---
id: CFG-RUN-05
title: "A wrong command line of `run` starts nothing, and says why"
priority: Low
test: ConfigRunTests.Run_WrongCommandLine_StartsNothing
links:
  testiny: 582
role: Reader
modes: []
covers: [run, arg0]
---

## Preconditions

`<rst>` has no configuration. `<probe>` is a program that prints a line when it starts.

## Steps

1. `run <rst>`
   Expected: Exit 2 and "Please specify the command to start after --" on the standard error; nothing on the standard output.
2. `run <rst> -- no-such-program-of-sform`
   Expected: Exit 2 and "'no-such-program-of-sform' is no program on the PATH." on the standard error; nothing on the standard output.
3. `run no-key -- <probe>`
   Expected: Exit 2 and "Please specify a valid annotation key" on the standard error; the probe does not start.
4. `run <rst> --github-env -- <probe>`
   Expected: Exit -1 and "Unrecognized option '--github-env'" on the standard error; the probe does not start.
5. `run <rst> -- <probe>`
   Expected: Exit 2 and "The configuration for '`<rst>`' has not been found." on the standard error; the probe does not start.
