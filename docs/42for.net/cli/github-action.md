# GitHub Action

<!--@include: ../platform/parts/early-access.md-->

The Storyteller configuration action brings the resolved configuration of an annotation into a GitHub Actions job: into the environment of the job, where every later step finds its values as variables, into a file, or both. It installs [`sform`](/cli/sform) and runs `sform story config export <key>` once, so the names, the masks and the refusals are those of [Export to GitHub Actions](/cli/sform#export-to-github-actions).

``` yaml
# The later steps read APP_DB__HOST, APP_DB__PASSWORD, …
environment: production   # the machine's rule names it, see Set up a federated machine
permissions:
  id-token: write         # the job signs in with a token of GitHub, without a stored secret
  contents: read
steps:
  - uses: akobr/mono.me/src/Platform/GitHubAction@<commit>
    with:
      key: exe.northwind.invoicing.production
      project: acme.billing
      endpoint: https://api.2s.42for.net/api
      client-id: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07   # the id of a federated machine
      export-env: true
      env-prefix: APP_
      cli-version: ${{ steps.sform.outputs.version }}   # packed first, see Until sform is published
      cli-source: ${{ runner.temp }}/sform
  - run: dotnet run --project src/Billing   # AddEnvironmentVariables("APP_")
```

The action lives in the [mono.me repository](https://github.com/akobr/mono.me/tree/main/src/Platform/GitHubAction) and has no release tags yet: pin a commit. It runs on Linux, macOS and Windows runners. No `sform` on NuGet has `story config export` yet, so every example installs the `sform` that the workflow packed in an earlier step (`cli-version` and `cli-source`), see [Until sform is published](#until-sform-is-published).

## Inputs

| Input | Default | Meaning |
|---|---|---|
| `key` | required | The annotation key of the configuration |
| `project` | | `<organization>.<project>`, passed as `STORYTELLER_PROJECT` |
| `view` | | Passed as `STORYTELLER_VIEW` |
| `endpoint` | | The address of the API, `/api` included, passed as `STORYTELLER_ENDPOINT` |
| `client-id` | | Passed as `STORYTELLER_CLIENT_ID`; a GUID in a job with `permissions: id-token: write` signs in with the job's OIDC token |
| `export-env` | `false` | Export the resolved configuration into the environment of the job |
| `env-prefix` | | A prefix of every name, for example `APP_`; with `export-env`, and for `output-file` in the `env` format |
| `allow-unprefixed` | `false` | Let `export-env` write the names of the configuration without a prefix |
| `allow-unresolved` | `false` | Export binding expressions that were not resolved as they are, instead of failing |
| `mask` | `bound` | `bound` masks the values that bindings produced, `all` every string and number |
| `output-file` | | Also write the resolved configuration to this file, best under `$RUNNER_TEMP`; a relative path is relative to the workspace |
| `format` | `env` | The format of `output-file`: `env`, `flat`, `properties`, `yaml`, or `json` for the content alone |
| `cli-version` | required | The exact version of `42.Platform.Cli` (`sform`) to install |
| `cli-source` | | An additional NuGet source of the tool, a URL or an absolute path |

Set `export-env`, `output-file` or both; without either, the action fails before it installs anything. `project`, `view`, `endpoint` and `client-id` become `STORYTELLER_*` variables only when they are not empty, so an empty input keeps the variable that the job sets.

## What the action does

1. It checks the inputs.
2. When the runner has no .NET 10 SDK, it runs `actions/setup-dotnet@v6` (see [.NET on the runner](#net-on-the-runner)).
3. It installs the `cli-version` of `sform` into a folder of its own under `$RUNNER_TEMP`, from nuget.org and `cli-source`, without reading the `nuget.config` of your repository. A second use of the action in the job reuses that folder.
4. It runs `sform story config export` once, with one resolved and one effective read: `sform` writes the `::add-mask::` commands first, then the variables to `GITHUB_ENV` with `export-env`, then `output-file`, and a summary with the names of the variables and the number of masked values, never a value.

The step fails with the exit code of `sform`, `2` when it refuses the configuration or the options; see [Export to GitHub Actions](/cli/sform#export-to-github-actions). `sform` sends anonymous usage data unless the job sets `DO_NOT_TRACK: 1`, see [Telemetry](/cli/sform#telemetry).

## Sign-in

Credentials are not inputs: `sform` reads them from the environment of the job or of the step, as in [Sign in from a pipeline](/cli/sform#sign-in-from-a-pipeline). An API key or a certificate names its project; client credentials and federated machines need `project`, or `STORYTELLER_PROJECT` or `STORYTELLER_KEY` in the job. [Authentication of machines](/platform/auth-machine) compares the kinds of machines.

The job signs in as a machine, so the platform's recent sign-in never stops it. The person who creates the machine, resets its key or replaces its federation rules needs one where the platform turns it on (by default under AuthKit): a sign-in of the last 10 minutes by default, see [Sign in](/cli/sform#sign-in).

A **federated machine** is the recommendation, as in the example at the top: GitHub gives the job a short-lived token, so there is no secret to store, to renew or to lose. See [Set up a federated machine](#set-up-a-federated-machine).

An **API-key machine** is the quickest start: the repository keeps its key as a secret. See [Set up an API-key machine](#set-up-an-api-key-machine). This job writes the configuration into a file for the one step that needs it:

``` yaml
steps:
  - uses: akobr/mono.me/src/Platform/GitHubAction@<commit>
    with:
      key: exe.northwind.invoicing.production
      output-file: ${{ runner.temp }}/billing.env
      cli-version: ${{ steps.sform.outputs.version }}   # packed first, see Until sform is published
      cli-source: ${{ runner.temp }}/sform
    env:
      STORYTELLER_ENDPOINT: https://api.2s.42for.net/api
      STORYTELLER_API_KEY: ${{ secrets.STORYTELLER_API_KEY }}
  - run: docker compose --env-file "$RUNNER_TEMP/billing.env" up --detach
```

A **certificate machine** works only where your deployment offers that kind; the hosted platform does not yet. See [Set up a certificate machine](#set-up-a-certificate-machine). The job writes its `.pfx` file from a secret under `$RUNNER_TEMP`:

``` yaml
- run: printf '%s' "$CERTIFICATE" | base64 --decode > "$RUNNER_TEMP/storyteller.pfx"
  env:
    CERTIFICATE: ${{ secrets.STORYTELLER_CERTIFICATE_BASE64 }}
- uses: akobr/mono.me/src/Platform/GitHubAction@<commit>
  with:
    key: exe.northwind.invoicing.production
    export-env: true
    env-prefix: APP_
    cli-version: ${{ steps.sform.outputs.version }}   # packed first, see Until sform is published
    cli-source: ${{ runner.temp }}/sform
  env:
    STORYTELLER_ENDPOINT: https://storyteller.example.com/api
    STORYTELLER_CLIENT_CERTIFICATE: ${{ runner.temp }}/storyteller.pfx
    STORYTELLER_CLIENT_CERTIFICATE_PASSWORD: ${{ secrets.STORYTELLER_CERTIFICATE_PASSWORD }}
```

## Secrets need more than a credential

A secret is a key/value pair of the view, and the configuration names it. A user with the `ContributorWithSecrets` role, or a higher one, stores the value and writes the name into the configuration:

``` bash
sform story kv set db.password --secret                                                    # asks for the value
sform story config set exe.northwind.invoicing.production -x "db.password=@db.password"    # the job gets the value here
```

The job gets the value when two things hold:

- **The machine has the scope `Secrets.Read`.** It gets its scopes when it is created: add `--scope secrets-read`.
- **The project gives its secrets to this kind of machine.** By default, every machine with the scope gets them. An Administrator can limit that with **Only these machines get secrets**, in the admin UI under **Settings → Secrets** or with `sform story kv policy set --secrets-for`:

| Only these machines get secrets | `--secrets-for` | API key, client credentials | Federated | Certificate |
|---|---|---|---|---|
| nothing ticked, the default | `any` | yes | yes | yes |
| Federated machines | `federated` | no | yes | no |
| Machines with a certificate | `certificate` | no | no | yes |
| both | `certificate,federated` | no | yes | yes |

The setting holds for every machine of the project, not only the machine of the job. Once your pipelines and services are federated, `federated` is a good choice: a copied API key then reads no secret.

When the project leaves the machine out, the API withholds the secrets, and the action stops with exit code `2` before it exports or writes anything. The message names the reason:

| Reason | What it means | What helps |
|---|---|---|
| `federation-required` | The project gives its secrets only to federated machines | Use a federated machine |
| `mtls-required` | The project gives its secrets only to machines with a certificate, or to these and to federated machines. Older projects may still have this limit | Use a machine the setting names. When your deployment offers no certificates, as the hosted platform, an Administrator changes the setting |

A withheld secret inside a longer expression, such as `@[Password=@db.password]`, fails the read itself (`422`). The action stops with exit code `2` then too, but the message names the path of that value and not the reason.

A machine without `Secrets.Read` gets the expressions of the secret bindings, such as `@db.password`, and the action stops the same way. `allow-unresolved: true` exports such expressions as they are; withheld secrets always stop the action. A configuration without secret bindings needs no `Secrets.Read`.

### Set up a federated machine

The project trusts GitHub, and the rule of the machine names the repository and the environment that may sign in. In this example, `acme.billing` is the project of the platform and `acme/billing` the repository on GitHub. Every step also works in the admin UI; the commands need the `sform` of [Until sform is published](#until-sform-is-published).

1. An Administrator enables the kind, as a new project enables API keys only: **Settings → Machine authentication**, or `sform account machine machine-auth`, which prints the policy. With `-k` it sets the whole policy, so name the kinds it printed, the default kind first, add `-k federated`, and add `-l` when the project has a certificate lifetime of its own.
2. An Administrator adds GitHub as a trusted issuer: **Machines → Add trusted issuer** with the template of GitHub Actions. The claim `repository_owner_id` lets in only the repositories of your own organization or account.
3. A user with the `ContributorWithSecrets` role creates the machine with its rule: **Machines → New machine** with the preset **Runtime with secrets** and the kind **Federated**. The audience is the token endpoint of the project, exactly and in the same case as the `endpoint` and the `project` of the job. The subject names the environment of the job. This needs a [recent sign-in](/cli/sform#sign-in), of the last 10 minutes.
4. The job gets the id of the machine as `client-id`, `permissions: id-token: write` and the same `environment`.

``` bash
gh api repos/acme/billing --jq '.owner.id, .id'              # the ids of the owner and the repository, here 65 and 74
sform account set -p acme.billing
sform account machine machine-auth                           # the enabled kinds, the default kind and the lifetime
sform account machine machine-auth -k api-key -k federated   # the kinds it printed, and federated; add -l to keep a lifetime of its own
sform account machine issuer set github --issuer https://token.actions.githubusercontent.com --require-claim repository_owner_id=65
sform account machine create -r --scope secrets-read -a exe.northwind.invoicing.production --issuer github \
  --audience https://api.2s.42for.net/api/v1/acme/billing/access/token \
  --subject repo:acme@65/billing@74:environment:production --claim repository_id=74
```

A repository created, renamed or transferred after 15 July 2026 has the two ids in its subject, as here. An older one has the names alone: `repo:acme/billing:environment:production`. When the exchange is refused (exit code `44`), compare the audience, the subject and the two ids with the job first.

### Set up an API-key machine

A new project enables API keys already. A user with the `ContributorWithSecrets` role creates the machine, with a [recent sign-in](/cli/sform#sign-in): **Machines → New machine** in the admin UI, with the preset **Runtime with secrets** and the kind **API key**, or with `sform`. The key is shown once, and the repository keeps it as the secret `STORYTELLER_API_KEY`:

``` bash
sform account machine create -r --scope secrets-read -k api-key -a exe.northwind.invoicing.production
gh secret set STORYTELLER_API_KEY                            # paste the AccessKey that machine create printed
```

Whoever has the key can use it until the machine is reset or deleted. `-a` keeps the machine to one execution and what lies below it.

### Set up a certificate machine

This works only where your deployment offers certificates; the hosted platform refuses the kind for now. `sform account machine create` without `-k` creates the default kind of the project, which is an API key unless an Administrator changed it. So a certificate machine takes `-k certificate`, and the project enables the kind first. Once:

1. An Administrator enables `Certificate` for the project. `sform account machine machine-auth` prints the policy. With `-k` it sets the whole policy, so name the kinds it printed, the default kind first, add `-k certificate`, and add `-l` when the project has a certificate lifetime of its own.
2. A user with the `ContributorWithSecrets` role creates the machine with `Secrets.Read` and writes its certificate to a file. `machine create` prints the password of the certificate once. Where the platform turns on its recent sign-in (by default under AuthKit), creating the machine needs one of that user (the last 10 minutes by default): an older session ends with exit code `44` and `StepUpRequired`, and [Sign in](/cli/sform#sign-in) says how to sign in again.
3. The repository gets two secrets: `STORYTELLER_CERTIFICATE_BASE64`, the file in base64 on one line, and `STORYTELLER_CERTIFICATE_PASSWORD`, the password. Then delete the file.

``` bash
sform account machine machine-auth                              # the enabled kinds, the default kind and the lifetime
sform account machine machine-auth -k api-key -k certificate    # the kinds it printed, and certificate
sform account machine create -r --scope secrets-read -k certificate -o storyteller.pfx
base64 -w0 storyteller.pfx | gh secret set STORYTELLER_CERTIFICATE_BASE64
gh secret set STORYTELLER_CERTIFICATE_PASSWORD                  # paste the password that machine create printed
rm storyteller.pfx
```

The certificate expires after the certificate lifetime of the project, or after the days that `-l` of `machine create` gives. Before then, the two secrets need a new certificate and its password.

## What later steps see

A variable in `GITHUB_ENV` reaches **every later step of the job**, actions of other authors included, and the log prints it in the `env:` block of every such step. Only masked values are hidden there, and a mask hides a value in the log, not from a step that reads the variable.

`mask: bound`, the default, masks the values that bindings produced, because the resolved read does not say which values are secret: it also masks public values that bindings produced, cannot recognise a secret stored as a plain value in the configuration, and masks a secret that a binding put into a longer string only as that whole string. Values shorter than four characters are not masked under `bound`; the summary names them. So export only what the job needs:

- a prefix keeps the names apart;
- `mask: all` masks every string and number, for a configuration that holds secrets as plain values;
- `output-file` under `$RUNNER_TEMP`, without `export-env`, keeps the values out of the environment of the other steps.

## Names

The names come from the configuration, so whoever edits the configuration could steer the later steps: `PATH`, `NODE_OPTIONS`, `LD_PRELOAD` or `RESTORESOURCES` change which tools run and where they get packages. `export-env` therefore needs `env-prefix`, for example `APP_`, or `allow-unprefixed: true` for a job where the people who edit the configuration may steer the job anyway.

Either way, `sform` refuses names that the runner reserves or that change how later steps or their tools run, compared without regard to case and with the prefix: `PATH`, `HOME`, `BASH_ENV`, `NODE_OPTIONS`, `CLASSPATH`, `HTTP_PROXY`, `RESTORESOURCES` and others, and every name that starts with `GITHUB_`, `RUNNER_`, `ACTIONS_`, `LD_`, `DOTNET_`, `NUGET_`, `MSBUILD`, `GIT_`, `STORYTELLER_` or `SFORM_`. The whole list is under [The refused names](/cli/sform#export-to-github-actions). No such list is complete, which is why the prefix is required. A value with U+0000, a variable longer than 32,767 characters and more than 512 KiB of variables are refused too.

## Until sform is published

The `sform` on nuget.org is older than `story config export`. Until a release has it, the workflow packs `sform` from the repository and passes the folder as `cli-source` and the packed version as `cli-version`. The action of a commit runs `story config export`, so pack `sform` from the same commit or a newer one: an older `sform` has no such command and fails.

``` yaml
steps:
  - uses: actions/checkout@v4
    with:
      repository: akobr/mono.me
      ref: <commit>
      path: mono.me
      fetch-depth: 0   # the version of sform is computed from the history
  - uses: actions/setup-dotnet@v6
    with:
      dotnet-version: 10.0.x
  - id: sform
    shell: bash
    working-directory: mono.me   # so its global.json chooses the SDK, not the one of your repository
    run: |
      dotnet pack src/Platform/Cli/src -o "$RUNNER_TEMP/sform"
      package=$(basename "$RUNNER_TEMP"/sform/42.Platform.Cli.*.nupkg .nupkg)
      echo "version=${package#42.Platform.Cli.}" >> "$GITHUB_OUTPUT"
  - uses: akobr/mono.me/src/Platform/GitHubAction@<commit>
    with:
      key: exe.northwind.invoicing.production
      export-env: true
      env-prefix: APP_
      cli-version: ${{ steps.sform.outputs.version }}
      cli-source: ${{ runner.temp }}/sform
    env:
      STORYTELLER_ENDPOINT: https://api.2s.42for.net/api
      STORYTELLER_API_KEY: ${{ secrets.STORYTELLER_API_KEY }}   # or a federated machine, see Sign-in
```

To run the commands of this page on your own machine, clone the repository, pack `sform` in it with `dotnet pack src/Platform/Cli/src -o <folder>`, and install the version in the name of the package: `dotnet tool install 42.Platform.Cli --global --version <version> --add-source <folder>`.

## .NET on the runner

`sform` is a .NET 10 tool: installing it needs the .NET 10 SDK, which also brings the runtime it runs on. When the runner has that SDK, the action uses it and changes nothing. When it does not, also when it has only the .NET 10 runtime or an older SDK, the action runs `actions/setup-dotnet@v6` with `10.0.x`, which changes `DOTNET_ROOT` and `PATH` **for the rest of the job**: the later steps run the .NET it installed. A job that needs another .NET sets it up itself, after the action or before it with .NET 10 included.
