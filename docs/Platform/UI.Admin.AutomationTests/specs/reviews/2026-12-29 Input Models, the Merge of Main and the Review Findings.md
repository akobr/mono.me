# Input Models, the Merge of Main and the Review Findings

Linear: [424-566](https://linear.app/424fun/issue/424-566/give-every-admin-ui-automation-test-a-defined-input-model), pull request [#301](https://github.com/akobr/mono.me/pull/301).

## Overview

This review continues [Input Models of the Admin UI Tests](2026-12-28%20Input%20Models%20of%20the%20Admin%20UI%20Tests.md), which executes the [spec of 2026-12-28](../2026-12-28%20Input%20Models%20of%20the%20Admin%20UI%20Tests.md). It covers what happened to the pull request on 2026-12-29: `main` with the types and features of an organization (424-458) was merged into it, the first four findings of an independent code review are fixed, and the tests that the merge changed are recorded again.

## What Was Done

### 1. The merge of `main`

Six files had conflicts. Both sides are kept in each:

| File | Resolution |
|---|---|
| `CLAUDE.md`, `docs/github/workflows.md`, the suite's `README.md` | The lists of the target-free checks name the rule of the input models and `FeatureLimitsTests` |
| `KeyValueSecretTests` (87) | The comment says when the test is skipped, and where its data is |
| `SettingsMachineAuthenticationTests` (157) | `EnableCredentialKindAsync` of `main` with the kind of the model |
| `SettingsSecretsPolicyTests` (179, 186) | `SaveRefusedAsync` of `main` after the levels of the model |

`main` added no test of a case, so the numbers stay: 256 tests, 214 models, 42 exceptions.

### 2. The check compares the rows with the model file

`ScenarioModelsCheck` looked only whether `<Class>.json` has the method's key. A test could run on rows written in code next to a key that nothing read any more. The rows of a method with a key must now be the variants of that key, all of them and in their order, with the names and the values that `JsonModels.Read` gives them. The check also reports a data source beside `JsonModels.Read`, and one that does not return `TestDataRow<…>` or a collection of it.

### 3. A reason and a model must be true

- `[NoInputModel]` on a test that takes a parameter (other than the token of TUnit) or has a data source is a problem.
- A variant of a case whose model holds no data is a problem. Before, an entry with only `$name` counted as a model.

No test of the suite broke either rule.

### 4. The rows of a plain test are its own

The rule "returns the variants of another test" took every display name that did not start with the method's name for a foreign variant, also in a plain test that names its rows itself. It now looks for the names of the variants of other methods in all model files of the assembly, so it still finds a copied data source, also one that reads the models of another class.

### 5. What is data

The rule said that a test without a model "picks nothing", but two of the 42 walk through choices: the presets of New machine (139) and the themes (76). The spec exempts "the choices a test only walks through to look at each". The guide ("What is data", "A test without data"), `automation-tests.md`, `test-cases.md`, the attribute's comment and the check's message say so now: such a test creates, enters and generates nothing, and picks nothing as its parameter.

Chapters 10 and 16 of the guide have the new messages of the check.
