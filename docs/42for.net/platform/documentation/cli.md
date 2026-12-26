---
pageClass: dev-guide
---

# sform & CI

**`sform`** is the platform's command line: for you at the keyboard, and for your pipelines at 2 a.m. The **GitHub Action** wraps it, so a workflow gets a resolved configuration in one step.

> If the admin UI is the living room, `sform` is the workshop. Same house, more tools on the walls.

## Install and sign in

```bash
dotnet tool install 42.Platform.Cli --global --prerelease
sform account                   # sign in through your browser, or scan the QR code with your phone
sform account set -p house.main # the default project (and -v for a view)
```

`--prerelease` gets the newest version; our prereleases are safe to use. No .NET on the machine? An [npm package and a single program](/cli/sform#install) come with the first public release. Every command has `--help`, and the help says which role a command needs.

## Eleven commands to start with

| You want to | Run |
| --- | --- |
| See the catalog | `sform story` |
| Create or update an annotation | `sform story set exe.northwind.invoicing.production` |
| Read an annotation | `sform story get sbt.northwind` |
| Read a configuration, merged | `sform story config exe.northwind.invoicing.production` |
| …resolved, as a `.env` | `sform story config exe.northwind.invoicing.production -r -f env --content-only` |
| Start an app with its configuration, no file involved | `sform run exe.northwind.invoicing.production -- npm run dev` |
| See which document set each value | `sform story config composition exe.northwind.invoicing.production` |
| Write a configuration | `sform story config set sbt.northwind -x "invoicing.currency=NOK"` |
| Undo a change | `sform story config restore sbt.northwind --version 2` |
| Take a view home as a git repository | `sform story export -f git -x` |
| Create a machine for a service | `sform account machine create -a exe.northwind.invoicing.production` |

`sform run` works for any language; the [Node & Python](node-python) page shows how. The full tour, with every option and exit code, is on the [sform page](/cli/sform).

## Machines for pipelines

Nobody types a code in a pipeline, so a pipeline signs in as a **machine**. Create it once; it prints the `STORYTELLER_*` variables the job needs. With them set, `sform` never asks anyone anything.

| The job | Create the machine with |
| --- | --- |
| Reads configurations | `sform account machine create` (`Annotation.Read`, `Configuration.Read`) |
| Reads secrets too | `sform account machine create -r --scope secrets-read` |
| Writes configurations | `sform account machine create -w` |
| Keeps a view in git (export and import) | `sform account machine create -w -m configuration-transfer,schema-write,template-write,annotation-manage` |

::: tip No secrets in your CI at all
A **federated** machine trusts the job's own token (GitHub Actions OIDC, Kubernetes service accounts, cloud identities) and stores no secret anywhere. See [Sign in from a pipeline](/cli/sform#sign-in-from-a-pipeline).
:::

With the scope `Secrets.Read` a machine gets the secrets, unless an Administrator keeps the project's secrets for some kinds of machines. [Secrets for machines](../auth-machine#secrets-for-machines) says how that works, and what to watch out for.

## The GitHub Action

```yaml
- uses: akobr/mono.me/src/Platform/GitHubAction@<commit>
  with:
    key: exe.northwind.invoicing.production
    export-env: true
    env-prefix: APP_
    cli-version: <the version of sform>
  env:
    STORYTELLER_ENDPOINT: https://api.2s.42for.net/api
    STORYTELLER_API_KEY: ${{ secrets.STORYTELLER_API_KEY }}
- run: dotnet run --project src/Invoicing   # reads APP_INVOICING__CURRENCY, …
```

- Every value the bindings produced is **masked** in the log before anything else happens. With the default `mask: bound`, values shorter than four characters stay unmasked; `mask: all` masks every string and number (see [masking](/cli/sform#export-to-github-actions)).
- `env-prefix` is required (or `allow-unprefixed: true`): a configuration must not be able to set `PATH` for your next step.
- `output-file` writes the configuration to a file too, as `env`, `flat`, `properties`, `yaml` or `json`.
- Pin a commit: the action has no release tags yet.

The whole story, including [secrets](/cli/github-action#secrets-need-more-than-a-credential) and the setup of a federated machine, is on the [GitHub Action page](/cli/github-action).

## Exit codes worth knowing

| Code | Means |
| --- | --- |
| `0` | Done |
| `2` | Wrong input: a key that doesn't exist, a file that isn't JSON, a request the API rejects |
| `3` | The service failed or couldn't be reached. Try again |
| `42` | Nothing to do: no changes |
| `44` | Not authorized: the sign-in failed, or the API said `401` or `403` |

Scripts can tell "fix it" (`2`, `44`) from "retry it" (`3`) without parsing a word of output.

`sform run` is the exception: it ends with the code of the app it started, and that may be a `3` too. When `sform` started nothing, the code is one of [its own](/cli/sform#start-an-app-with-its-configuration), and standard error says "Nothing was started." An app that calls `sform run` itself can pass that text on, though. So don't retry a `3` without looking, or the app may run twice.
