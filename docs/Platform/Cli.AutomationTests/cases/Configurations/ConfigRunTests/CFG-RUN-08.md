---
id: CFG-RUN-08
title: "`run` takes its project from `--projectKey` and its view from `-v` or `--view`"
priority: Medium
test: ConfigRunTests.Run_ContextOptions_TargetProjectAndView
links:
  testiny: 585
role: Owner
modes: [P]
covers: [--projectKey, -v, --view]
---

## Preconditions

`<A>` is the target project and the default (`account set -p <A>`), `<B>` the disposable project with `a=1` on `<rst>` in `<view>`. `<probe>` is a program that prints one line of JSON with the variables it is asked for (`--env <NAME>`).

## Steps

1. `run <rst> --projectKey <B> --view <view> -- <probe> --env A`
   Expected: Exit 0. A is `1`.
2. `run <rst> --projectKey <B> -v <view> -- <probe> --env A`
   Expected: Exit 0. A is `1`.
3. `run <rst> -- <probe> --env A`; `run <rst> --projectKey <B> -- <probe> --env A`
   Expected: Each ends with 2 and "The configuration for '`<rst>`' has not been found." on the standard error; the probe does not start.
