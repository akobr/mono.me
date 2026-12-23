# sform

<!--@include: ../platform/parts/early-access.md-->

A simple CLI interface for developers, dev ops engineers, and your infrastructure specialists to interact with the 2S Platform, no matter where it is hosted and how.

Every command has a help: `sform <command> --help` (or `-h`, `-?`) shows what it does, its options and its commands. When a command or an option needs more than the Reader role to read or the Contributor role to change the data of a view, or when it manages access (access points, machines, trusted issuers, shared certificates, the key/value policy), the first sentence of its description ends with a note, such as "(for contributors)" or "(for administrators)". The note names the lowest role, and a higher role may run it too: an Owner runs what is for administrators. A group has a note only when every command below it needs the same role, so `sform account machine` has none. Where the role depends on the values or the data, such as the scopes of a machine or a secret key, the help gives the rule: in the option, as `--scope` of `sform account machine create` and "(secret rights needed)" of `sform story kv get --reveal` do, or after the options, as for `sform account machine delete` and `sform account points create`. A machine has no role. Where it matters, the help of the command also says after the options what a machine needs or that it cannot, as for `sform story export` and `sform story kv audit`.

## Install

`sform` comes in three ways, all with the same commands. Only the dotnet tool needs .NET.

::: warning Not published yet
The npm package and the builds on GitHub come with the first public release of `sform`. Until then, install a `sform` packed from the repository, as [Until sform is published](/cli/github-action#until-sform-is-published) shows; that way needs the .NET SDK. It talks to a local API, so for the hosted platform set `general.baseUrl` to `https://api.2s.42for.net/api` in its `app.config.json`, and delete the section `authentication`. The file is in the folder of the tool, `~/.dotnet/tools/.store/42.platform.cli/<version>/42.platform.cli/<version>/tools/net10.0/any`; one next to the `sform` in `~/.dotnet/tools` is not read.

With Node and the .NET SDK you can also build the program without .NET yourself, which needs no such change. In a clone of the [repository](https://github.com/akobr/mono.me), `node src/Platform/Cli/standalone/src/build.mjs` puts it into `.artifacts/sform-standalone`.
:::

**With npm**, on a machine with Node 18 or newer. The package belongs to your project, so the whole team runs the same version. npm downloads the build for your system.

``` bash
npm install --save-dev @42for.net/sform
npx sform account
```

In the `scripts` of `package.json` you write `sform` without `npx`.

**As one program**, without Node or .NET. Download the archive for your system from the [releases on GitHub](https://github.com/akobr/mono.me/releases) and unpack it into a folder on your `PATH`. Keep `app.config.json` next to `sform`: it holds the address of the platform.

| System | x64 | arm64 |
|---|---|---|
| Windows | `sform-<version>-win-x64.zip` | `sform-<version>-win-arm64.zip` |
| Linux (glibc) | `sform-<version>-linux-x64.tar.gz` | `sform-<version>-linux-arm64.tar.gz` |
| macOS | `sform-<version>-osx-x64.tar.gz` | `sform-<version>-osx-arm64.tar.gz` |

Each release has a `SHA256SUMS` file. Download it into the same folder and check the archive before you unpack it:

``` bash
sha256sum -c --ignore-missing SHA256SUMS        # Linux
shasum -a 256 -c --ignore-missing SHA256SUMS    # macOS
```

``` powershell
(Get-FileHash sform-<version>-win-x64.zip).Hash    # compare it with the line of SHA256SUMS, in any case
```

The programs are not signed yet. Windows may show "Windows protected your PC" for a file from a browser: **More info**, then **Run anyway**. macOS blocks a file from a browser until you remove its mark: `xattr -d com.apple.quarantine sform`. An archive you download with `curl`, and the npm package, have no such mark.

**As a dotnet tool**, with the .NET 10 SDK:

``` bash
dotnet tool install 42.Platform.Cli --global --prerelease
```

**What Linux needs.** The builds without .NET run on systems with glibc, such as Ubuntu 22.04 and Debian 12 or newer, and not on Alpine. For HTTPS they need OpenSSL and `ca-certificates`, which slim container images leave out: `apt-get install openssl ca-certificates`. Without OpenSSL, a command that needs HTTPS or encryption says so, starts nothing and ends with exit code `2`; `sform --version` and the help work, and no telemetry is sent. To keep your session, `sform` needs `libsecret` and a keyring. Without them it says so and ends with exit code `2`; keep the session in a file instead, see [Where sform keeps its files](#where-sform-keeps-its-files). A machine that signs in with [variables](#sign-in-from-a-pipeline) needs no keyring.

## Sign in

Sign in with your account. The tool prints an address and a code, and waits while you confirm them in a browser. `-b` or `--browser` opens the address for you, without a shell:

- with the program in `SFORM_BROWSER`, when it is set. The variable names the program only, a name on the `PATH` or a full path, without arguments, and gets the address as its only argument; a program that needs arguments goes into a small script;
- else with `BROWSER`, read as other tools read it: a list of commands separated by `:` (`;` on Windows), each a program that gets the address, or a command line with `%s` where the address goes, such as `BROWSER='firefox --new-window %s'`. The commands are tried in order, then your default browser;
- else with your default browser.

When the browser cannot be started, `sform` says so and waits for the sign-in all the same.

**A QR code for your phone.** In a terminal, the prompt also draws a QR code under the address and the code, black on white, so you can sign in on your phone instead of opening or copying the address. Where the sign-in service gives an address with the code filled in (AuthKit), the QR code holds that address, and its caption names the code, so you compare it with the page: "Or scan this QR code with your phone to open the page with the code `<code>` filled in:". Where it gives none (Entra ID), the QR code opens the sign-in page, which asks for the code: "Or scan this QR code with your phone to open the page, then enter the code `<code>` there:". The address, the code and `-b` stay as they are, so any of them works.

For the address of AuthKit, the QR code needs a window of at least 44 columns, and of 24 lines at 80 columns: the code takes 21 lines, its caption 2 (3 in a window narrower than 48 columns, as it wraps) and `sform` waits on the line after it, so a usual window of 80 × 24 shows it whole. The QR code always ends the prompt: with `-b`, a browser that cannot start says so above it. Shorter addresses need less. A smaller window gets one line instead, "The terminal is too small for a QR code; it needs `<columns>` columns and `<lines>` lines.", and the sign-in goes on: enlarge the window and run `sform account` again if you want it. `sform` draws no QR code when its output is not a terminal (a pipe, a file, a CI job, see [Run without a terminal](#run-without-a-terminal)), with `NO_COLOR` set, with `TERM=dumb`, or with `SFORM_QR_CODE=never`, which leaves it out everywhere. A terminal that draws the block characters `█▀▄` two cells wide (an "ambiguous width" setting, or some CJK fonts) shows a QR code a phone cannot read: set `SFORM_QR_CODE=never` there.

``` powershell
sform account
sform account --browser
sform account -o org_01JC3W6ZT4B2Q5N8M0R7K9X1YD
```

If you belong to several organizations, `sform` asks which one to sign in to after you confirm the code. `-o` or `--organization` with the id of the organization answers it up front, and is required where `sform` has no terminal to ask in (see [Run without a terminal](#run-without-a-terminal)): then `sform` stops with exit code `2` and lists your organizations with their ids and names on standard error. An id you are not a member of also ends with exit code `2`, the organization named, and no session is kept. `-o` takes the id of the organization in the sign-in service (WorkOS), not the name of a 2S organization of `-p <organization>.<project>`. With a stored session, `-o` checks that the session belongs to that organization: another one, or none, ends with exit code `2`, and `sform account logout` comes first. A deployment that signs in with Entra ID has no organizations, and refuses `-o`.

A declined sign-in ends with exit code `44`, a code that expired before you confirmed it with `2`, and a sign-in service that cannot be reached with `3`.

Every other command uses the stored session and refreshes it silently. `sform account logout` signs you out.

**A new account.** After your first sign-in, `sform account` says that your account is not registered and ends with exit code `43`. `sform account register` creates it in a terminal: it asks for the name of your organization and of its first project, and makes that project your default project. On a platform that asks for agreements, it first asks two questions. "How do you sign up?" takes "As a business (a company, a sole trader, or for my employer)" or "As a private person (for myself, outside any business)"; no answer is preselected, so you pick one with the arrow keys. "Are you at least 18 years old?" takes `y` or `n`: a no prints "You must be at least 18 to sign up.", creates nothing and ends with exit code `40`. Then, before the names, it names the agreements your answer accepts, with their versions and links. As a business, that is "By creating the account, you accept the Customer License Agreement `<version>` (`<url>`) and the Data Processing Agreement `<version>` (`<url>`)." As a private person, it is the Customer License Agreement alone, followed by "The Privacy Policy says how we handle your personal data (`<url>`)." when the platform names one. Creating the account accepts these versions: `sform` sends your answer (`SignedUpAs`: `Business` or `Consumer`), the confirmed age (`AgeConfirmed`) and the versions, as a private person without a version of the Data Processing Agreement, and the account keeps which ones it accepted, when, and how you signed up. When they change while you answer, no account is created: `sform` shows the new versions of the agreements of your answer and their links and ends with exit code `2`, so you read them and run the command again (when the platform stopped asking for them meanwhile, it only asks you to run it again). A platform that asks for no agreements, such as one you host yourself, asks neither question and names none. For a registered account, `sform account register` says so and ends with `0`.

On the hosted 2S Platform (`general.baseUrl` is `https://api.2s.42for.net/api`), the message about an account that is not registered goes on with the other way to create it: the onboarding of the admin UI at `https://app.2s.42for.net`, which also offers the [exhibition](../platform/live-demo.md); then `sform account set` picks the default project. Every platform follows it with the address of this documentation, and on the hosted platform a QR code of the admin UI for your phone ends it.

**Another project or organization.** `sform account points create` creates a project in a terminal and makes it your default project. It lists the organizations of your account and **Create new**, which asks for the name of the new organization and then "Is your organization personal or commercial?". The answers are "Commercial (for a company, a sole trader, or my employer)" and "Personal (for myself, outside any business)"; no answer is preselected. If you signed up as a private person, `sform` doesn't ask: the organization is personal, and for a commercial one you first [switch to business](../platform/admin-ui.md#the-agreements) on the account page of the admin UI. An account has at most one personal organization. The refusal of a second one names the one you have (`PersonalOrganizationExists`). A project in an existing organization takes the type of that organization. `sform account register` doesn't ask for the type either: a private person gets a personal organization, everybody else a commercial one.

**What an organization can use.** A platform can turn a feature off, and the plan of an organization can leave it out. `sform account points get -p acme`, or with one of its projects (`-p acme.web`), needs the Administrator role there. It lists the members, then the type and the plan of the organization, and each kind of machines, level of secrets and other feature that it can't use or has from an add-on:

``` text
# Access point acme
 - 4f8b2c71 [Owner]

# Organization acme
  Type: Commercial
  Plan: Starter, until 2027-12-31 01:00
  Not available:
   - Machine kind Certificate: not in the plan; existing machines work until 2027-02-25 01:00
   - Machine kind CertificateAndApiKey: not in the plan; existing machines work until 2027-02-25 01:00
   - Machine kind ClientCredentials: not offered by this deployment
   - Secret level Byok: not in the plan; existing secrets go on
   - Secret level Hyok: not in the plan; existing secrets go on
   - External stores: not offered by this deployment
   - Single sign-on: not offered by this deployment
  From an add-on:
   - Secret level Hsm, until 2027-03-01 01:00
```

- External stores and single sign-on don't exist yet, so every platform lists them as not offered.
- A platform without plans shows no plan. When the platform can't read the plan at the moment, `sform` says so, and whether the last known plan decides.
- Dates are in the local time of your computer.
- An older platform doesn't answer the plan and the features: `sform` then lists the members as before.

**Next steps.** `sform account` (and `sform login`) ends with where to go next whenever it shows your account: after a new sign-in, and when you are already logged in, also without a default project, which still ends with `43`. So does `sform account register` after it created the account. On the hosted platform, these are the admin UI (`https://app.2s.42for.net`), the exhibition (`https://exhibition.2s.42for.net`, the live demo) and the documentation (`https://42for.net/platform/documentation/`). On any other platform, such as one you host yourself or a local API, it is the documentation alone, as `sform` does not know where its admin UI is.

These help links fit the hosted platform. `general.showHelpLinks` in `app.config.json`, next to `general.baseUrl` in the folder of the installed tool, turns them off with `false`: then `sform account` and `sform account register` print neither the next steps nor the onboarding of the admin UI, its QR code or the address of this documentation, and an account that is not registered gets only the sentence that says so. `SFORM_general__showHelpLinks=false` does the same for a run, or for every run when it is in your profile. The QR code of the sign-in page is no help link: `SFORM_QR_CODE` turns it off.

**A recent sign-in.** Where the platform turns it on (by default a deployment that signs in with AuthKit; not with Entra ID or Keycloak, and not a local Debug build of the API), reading or writing secret values, changing roles and members, inviting people, and creating or resetting machines need a sign-in of the last 10 minutes, unless the platform sets another window. A refresh keeps the time of your sign-in, so a session older than that gets "This needs a recent sign-in: a sign-in counts for 10 minutes.", the error code `StepUpRequired` and a hint, and ends with exit code `44`. A resolved configuration is the exception: it is still read, with the secret bindings as their expressions, and `sform` warns about it (exit code `0`, see [Read a configuration](#read-a-configuration); `story config export` stops with `2`, and so does `sform run` when the configuration has secrets). `sform account logout` clears only the session of `sform`, and a code you approve in a browser that is still signed in may not count as a new sign-in. So:

1. Sign out in the browser first (**Sign out** in the admin UI ends the browser's session).
2. Run `sform account logout`, then `sform account`, and approve the new code; in a private window if you did not sign out in the browser.
3. Repeat the command. After `sform story config set -r`, whose write is stored by then, read the configuration with `sform story config <key> -r` instead of repeating the write.

Machines never need it. An older `sform` prints its general refusal for the same answer; the remedy is the same. A refusal that stays right after a new sign-in means that the tokens of the platform's identity provider do not carry the time of the sign-in (`auth_time`), for example Entra ID with the step-up turned on: no sign-in helps then, and only the platform's administrator can change it.

`sform account set -p <organization>.<project>` picks the default project and view of the commands without `-p` and `-v`; without `-p` it offers your projects to choose from, in a terminal. They are kept with your other preferences in `sform.settings.json`, see [Settings](#settings).

## Sign in from a pipeline

In a CI/CD pipeline or a GitHub Action nobody can type a code, so `sform` signs in as a machine instead. Create the machine once, then give the job the variables that `sform account machine create` prints. The `sform` on nuget.org is from 2024 and too old for the examples below. Until we publish a new one, replace their `dotnet tool install` line with the first three steps (checkout, .NET and pack) of [Until sform is published](/cli/github-action#until-sform-is-published) and the install step of [Authentication of machines](/platform/auth-machine#github-actions). With any of them set, `sform` never asks anyone to sign in, and it stores no credential or token.

`sform` reads the same `STORYTELLER_*` variables as the .NET configuration provider and the C# SDK, so one set of variables serves a job that runs `sform` and an application that reads its configuration.

| Machine | Variables |
|---|---|
| API key | `STORYTELLER_API_KEY` |
| Certificate | `STORYTELLER_CLIENT_CERTIFICATE`, `STORYTELLER_CLIENT_CERTIFICATE_PASSWORD` |
| Certificate and API key | all three of the above |
| Client credentials | `STORYTELLER_CLIENT_ID`, `STORYTELLER_CLIENT_SECRET`, `STORYTELLER_TOKEN_URL`, `STORYTELLER_TOKEN_SCOPE` |
| Federated | `STORYTELLER_CLIENT_ID`, the machine id, and `STORYTELLER_TOKEN_FILE`, a file with a token of your platform; in a GitHub Actions job with `permissions: id-token: write`, the machine id alone; on an Azure host with a managed identity, the machine id and `STORYTELLER_MANAGED_IDENTITY_RESOURCE` |
| Any bearer token | `STORYTELLER_TOKEN_FILE` without `STORYTELLER_CLIENT_ID`, a file the token is read from before every request |

Pick a federated machine where your platform can give the job a token, as GitHub Actions, Kubernetes and Azure do: it has no secret to store. An API key is the quickest start. Certificates work only where your deployment offers them; the hosted platform does not yet. A new project enables API keys only, so an Administrator enables another kind first, with `sform account machine machine-auth`. A job that receives secret values also needs the scope `Secrets.Read`, see **Secrets need more than a credential** under [Export to GitHub Actions](#export-to-github-actions).

Every machine also needs `STORYTELLER_ENDPOINT`, the address of the API, `/api` included. An API key or a certificate already names its project. For the other kinds, set `STORYTELLER_PROJECT=<organization>.<project>`, set `STORYTELLER_KEY` to a full key of the project, or pass `-p` to each command. `STORYTELLER_KEY` is the key the configuration provider reads, `@<organization>.<project>.<view>.<annotation key>`: `sform` works on its project and, unless `-v` or `STORYTELLER_VIEW` names a view, in its view; `-p` or `STORYTELLER_PROJECT` naming another project replaces both.

The older names still work, but are deprecated, and `sform account` names them: `STORYTELLER_API_URL` (now `STORYTELLER_ENDPOINT`), `STORYTELLER_CERTIFICATE_FILE` and `STORYTELLER_CERTIFICATE_PASSWORD` (now `STORYTELLER_CLIENT_CERTIFICATE` and `STORYTELLER_CLIENT_CERTIFICATE_PASSWORD`), and `STORYTELLER_SUBJECT_TOKEN_FILE` (now `STORYTELLER_TOKEN_FILE` with `STORYTELLER_CLIENT_ID`). A new and an old name with different values stop the job.

A federated machine has no secret. `sform` exchanges the platform token for a short-lived Storyteller token at the token endpoint of the project, `<STORYTELLER_ENDPOINT>/v1/<organization>/<project>/access/token`, and exchanges again before that token expires. In GitHub Actions it asks the runner for the platform token itself, for the audience of that address, so the audience of the machine's GitHub rule must be exactly that address, in the same case: use the `TokenEndpoint` and the variables that `sform account machine create` prints. A token from a file is sent as it is, so its audience is whatever your platform put in it, and the rule's audience must match that instead. The `TokenEndpoint` is a good choice where you pick the audience yourself, as in the Kubernetes example below.

On an Azure host with a managed identity (App Service, Functions, Container Apps, a virtual machine or a scale set), `sform` asks the managed identity for the platform token itself. Set `STORYTELLER_MANAGED_IDENTITY_RESOURCE` to the identifier URI of the app registration that stands for Storyteller, `api://<appId>`, and for a user-assigned identity also `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` to its client id. The audience of the machine's rule is then the app registration's, not the `TokenEndpoint`: `<appId>` when the registration issues version 2 tokens, `api://<appId>` with version 1.

`STORYTELLER_CLIENT_ID` decides what `STORYTELLER_TOKEN_FILE` holds: without it, a token the API accepts, sent as it is; with it, a token of your platform, which `sform` exchanges. Earlier versions of `sform` refused the two together, so check that a job with a bearer token file has no `STORYTELLER_CLIENT_ID` left over. They also ended with exit code `3` where a refused token request now ends with `44`, and they made one token request where `sform` now retries transient failures.

``` yaml
# GitHub Actions, API-key machine: the key is a secret of the repository
- run: dotnet tool install 42.Platform.Cli --global --prerelease
- run: sform story config set sbt.northwind -i configuration/northwind.json
  env:
    STORYTELLER_ENDPOINT: https://api.2s.42for.net/api
    STORYTELLER_API_KEY: ${{ secrets.STORYTELLER_API_KEY }}
```

Client credentials go into `env:` the same way, from secrets of the repository. A certificate is a file, which the job writes from a secret first, see [Set up a certificate machine](/cli/github-action#set-up-a-certificate-machine).

``` yaml
# GitHub Actions job, federated machine: no secret, no file
runs-on: ubuntu-latest
permissions:
  id-token: write
  contents: read
env:
  STORYTELLER_ENDPOINT: https://storyteller.example.com/api
  STORYTELLER_KEY: "@acme.billing.production.sbt.northwind"   # the project and view of sform, the key of the provider
  STORYTELLER_CLIENT_ID: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07
steps:
  - uses: actions/checkout@v4
  - run: dotnet tool install 42.Platform.Cli --global --prerelease
  - run: sform story config set sbt.northwind -i configuration/northwind.json
```

``` yaml
# Kubernetes, federated machine: a projected token for the token endpoint
containers:
  - name: sync
    env:
      - { name: STORYTELLER_ENDPOINT, value: https://storyteller.example.com/api }
      - { name: STORYTELLER_PROJECT, value: acme.billing }
      - { name: STORYTELLER_CLIENT_ID, value: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07 }
      - { name: STORYTELLER_TOKEN_FILE, value: /var/run/secrets/storyteller/token }
    volumeMounts:
      - { name: storyteller-token, mountPath: /var/run/secrets/storyteller, readOnly: true }
volumes:
  - name: storyteller-token
    projected:
      sources:
        - serviceAccountToken:
            path: token
            audience: https://storyteller.example.com/api/v1/acme/billing/access/token
```

``` text
# Azure App Service, Functions or Container Apps, federated machine: the app settings, no secret, no file
STORYTELLER_ENDPOINT=https://storyteller.example.com/api
STORYTELLER_KEY=@acme.billing.production.sbt.northwind
STORYTELLER_CLIENT_ID=3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07
STORYTELLER_MANAGED_IDENTITY_RESOURCE=api://<appId>
```

`sform account` checks the variables without calling the account API, which is a good first step of a job. For client credentials and a federated machine it also gets a token; a federated machine needs `STORYTELLER_PROJECT` or `STORYTELLER_KEY` for that, as `sform account` has no `-p`. A wrong setting or a missing token file stops the job with exit code `2`. A token endpoint, GitHub or managed identity request that fails, after up to three retries, or gets no answer within 100 seconds stops it with `3`. Rejected credentials, a refused exchange, or a token request that is refused or redirected stop it with `44`.

A machine can do what its scopes allow, and it gets them when it is created. **Runtime scopes** read and write single documents. **Management scopes** add bulk and structural work, on top of the runtime scope of the operation. `sform account machine create` picks them:

| Option | Scopes |
|---|---|
| `-r` | `Annotation.Read` and `Configuration.Read`. The default: `sform` adds them whenever no runtime scope is given. |
| `-w` | The scopes of `-r`, and `Annotation.Write` and `Configuration.Write` |
| `--scope` | Any scope of the table below |
| `-m` | A management scope; a runtime scope is refused, with a hint to use `--scope` |

`--scope` and `-m` take several values separated by commas, or repeat. A value is the kebab name, the scope string or the enum name, in any case (`secrets-read`, `Secrets.Read`, `SecretsRead`). An unknown value, or a runtime scope given to `-m`, prints the allowed names and stops with exit code `2` before any call. The API adds the read scope of every write scope, so `--scope configuration-write` gives `Configuration.Read` too.

| `--scope` | Scope | Enum name | Group | Needed by |
|---|---|---|---|---|
| `annotation-read` | `Annotation.Read` | `AnnotationRead` | Runtime | `sform story` (the list), `get`, `deleted` and `history`, and the reads of `edit`; `sform project settings`, as `configuration-read` also allows |
| `annotation-write` | `Annotation.Write` | `AnnotationWrite` | Runtime | `sform story set` and `edit` |
| `configuration-read` | `Configuration.Read` | `ConfigurationRead` | Runtime | the reads of `sform story config`, `schema`, `template` and `kv`; `sform project settings`, as `annotation-read` also allows |
| `configuration-write` | `Configuration.Write` | `ConfigurationWrite` | Runtime | the writes of `sform story config` and `kv`; with `schema-write` or `template-write`, those of `schema` and `template` |
| `secrets-read` | `Secrets.Read` | `SecretsRead` | Runtime | the values of secrets: `sform story kv get --reveal`, `sform story config <key> --resolved`, `sform story config export <key>`, `sform run <key>`, `sform story kv export --include-secrets` |
| `secrets-write` | `Secrets.Write` | `SecretsWrite` | Runtime | `sform story kv set` of a secret, and `sform story kv protect` |
| `configuration-transfer` | `Configuration.Transfer` | `ConfigurationTransfer` | Management | `sform story export` and `import`, `sform story kv export` and `import`; an import of a view also needs `schema-write`, `template-write` and `annotation-manage` for those kinds |
| `schema-write` | `Schema.Write` | `SchemaWrite` | Management | the writes (`restore` too) and deletes of `sform story schema`, and `sform story import` of schemas |
| `template-write` | `Template.Write` | `TemplateWrite` | Management | `sform story template set`, `edit`, `delete` and `restore`, and `sform story import` of templates |
| `annotation-manage` | `Annotation.Manage` | `AnnotationManage` | Management | `sform story delete` and `restore`, `sform story set --restore-deleted`, the **Restore and edit** of `sform story edit`, and `sform story import` of annotations |
| `keyvalue-manage` | `KeyValue.Manage` | `KeyValueManage` | Management | `sform story kv protect` and `restore` |

``` powershell
sform account machine create                                    # Annotation.Read and Configuration.Read
sform account machine create -r --scope secrets-read            # a service that also receives its secrets
sform account machine create -w -m configuration-transfer,schema-write,template-write,annotation-manage   # a pipeline that keeps a view in a git repository
sform account machine create --scope configuration-write -m schema-write,template-write   # a pipeline that deploys schemas and templates
```

`--scope secrets-read` alone gives only `Secrets.Read`, because it is a runtime scope: add `-r` or `-w` for the documents themselves. Creating a machine needs the Contributor role, the `ContributorWithSecrets` role when it gets `Secrets.Read` or `Secrets.Write`, and the Administrator role when it gets a management scope; resetting it, replacing its federation rules and deleting it (`sform account machine delete`) need the same role. Creating, resetting and replacing the rules also need a [recent sign-in](#sign-in); deleting does not. `sform account machine` lists the machines with the columns `Id`, `Scopes` (the runtime scopes), `Kind`, `Secret`, `RestrictionTo` and `Management` (the management scopes).

Without a scope it needs, the API answers `403` with a message that names the scope, such as "This operation needs the scope Annotation.Manage, which the machine was not created with.", and `sform` prints it. Machines created before these scopes existed have none: their API keys and certificates get `401`, their client credentials `403`, and a federated machine gets no token. A machine cannot be edited: create a new one with the scopes the job needs.

::: warning
Commands print what they read or write, and the job log keeps everything a step prints. A step that prints a resolved configuration with secrets puts those values into the log, and `--export` alone still prints the whole model. To use a configuration in a job, run `sform story config export`: it masks the values that bindings produced before it writes anything else, then puts the configuration into the environment of the job with `--github-env`, into a file with `--export`, or both, and prints no value. `sform story config` with `--export` and `--format` or `--content-only` also prints nothing, but masks nothing either. See [Export to GitHub Actions](#export-to-github-actions).

The runner also reads `##[command]` anywhere in a line that a step prints as a workflow command, so a printed configuration can set outputs or annotations of the step through its names and values. The messages of `sform` write every `#` as `\u0023`.
:::

::: tip
The details, such as the token URL rules, the certificate header for a local API, how a federated machine gets and renews its token, and every exit code, are in [the technical documentation](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md#machine-sign-in-for-pipelines). [Scopes of machines](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md#scopes-of-machines) lists the operations of every scope.
:::

## Read a configuration

`sform story config <key>` prints the configuration of an annotation: its whole model, with the version and the audit stamp, as coloured JSON. `-r` reads the resolved configuration, with its bindings evaluated, and `--version <n>` the stored content of a version.

::: warning
`--format`, `--content-only`, `--env-prefix` and `sform story config export` are newer than the `sform` on NuGet, which ends such a command as an unrecognized option or argument. Until a release has them, install a `sform` packed from the repository, as [Until sform is published](/cli/github-action#until-sform-is-published) shows.
:::

``` text
sform story config <key> [-r|--resolved | --version <n>] [-f|--format json|flat|properties|env|yaml]
                         [--content-only] [-e|--export <file>] [--env-prefix <PREFIX>]
```

`--format` writes the content alone in a flat format: `flat`, a JSON object of the .NET `IConfiguration` keys (`db:hosts:0`); `properties` for Spring Boot (`db.hosts[0]`); `env`, a `.env` file (`DB__HOSTS__0`); or `yaml`. `sform` formats the content itself, with the library the API uses for `?format=`, so the text is the same as the API's, also for `--version`. `--env-prefix APP_` puts a prefix before every `env` name (`APP_DB__HOST`), as .NET `AddEnvironmentVariables("APP_")` expects; it applies to `--format env` only. A document a format cannot write, for example a name with a space in `env`, stops the command with the rule and the JSON path of the name. The formats and their rules are in [Configuration Formats](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/configuration-formats.md).

| Options | Standard output | The `--export` file |
|---|---|---|
| None, or `--format json` | The model, with line numbers and colours | The model; `sform` asks before it replaces a file |
| `--format flat`, `properties`, `env` or `yaml` | The text with line numbers, without colours; nothing with `--export` | The text |
| `--content-only` | The content alone, as it is: the text of the format, or for `json` the content of the model, indented by two spaces (`{}` without content); nothing with `--export` | The same |

- With `--format flat`, `properties`, `env` or `yaml`, or `--content-only`, the content is written as UTF-8 without a byte order mark and with LF line ends, also to a Windows console. The `--export` file is then replaced without asking, and on Linux and macOS a file of a resolved configuration is readable and writable by its owner alone (mode `0600`) from the moment it exists: `sform` writes a new file next to it and moves it over the old one, so a reader that opened the old file keeps that file, and a symbolic link at the path is replaced, not followed. The model (no option, or `--format json` alone) is exported as before: `sform` asks before it replaces a file, and the file gets the default permissions.
- With `--content-only`, every message of the command goes to standard error, one line each, so standard output holds the content alone and can be piped or redirected. Parsing errors, sign-in failures, refusals of the API (`401`, `403`) and crashes are still printed to standard output; they end with a non-zero exit code, and the `--export` file is not written.
- Windows PowerShell 5.1 re-encodes what `>` redirects, so use `--export` there. PowerShell 7 and the other shells keep the bytes.

``` powershell
sform story config exe.northwind.invoicing.production -r -f env --content-only > billing.env
sform story config exe.northwind.invoicing.production -r -f yaml -e values.yaml
sform story config exe.northwind.invoicing.production --version 3 -f properties --content-only
```

A resolved configuration holds secret values only for a caller with the right to read secrets: a user with the `ContributorWithSecrets` role, or a machine with `Secrets.Read`, unless the project gives its secrets only to other kinds of machines. When the API withholds the secrets (`X-2S-Secrets-Withheld`), the values of secret bindings are their expressions, and `sform` warns about it with what helps for the reason: a federated machine for `federation-required`, a machine with a certificate, a federated one when the project's setting names both, or a change of that setting, for `mtls-required` (see **Which machines get secrets** under [Export to GitHub Actions](#export-to-github-actions)), a sign-in of your own for `actor-restricted`, and a new sign-in for `step-up-required` (see [Sign in](#sign-in)). A machine without `Secrets.Read` gets the expressions without that header: when a resolved value starts with `@`, `sform` also reads the effective configuration, and warns about every value that is still the expression the effective configuration has at the same path. Warnings and errors name paths, never a value. To hand a resolved configuration to a CI job with masks, use `sform story config export`, see [Export to GitHub Actions](#export-to-github-actions). To start a program with it, without a file, use `sform run`, see [Start an app with its configuration](#start-an-app-with-its-configuration).

| Exit code | When |
|---|---|
| `0` | The configuration was printed or written |
| `2` | Nothing was written: an invalid key, format or prefix; options that do not go together (`--version` with `--resolved`, `--env-prefix` without `--format env`); a configuration or version that does not exist; a request the API rejects (`400`, `409`, `412`, `501`); a document the format cannot write; a binding that cannot be evaluated (`422`). Also an `--export` file of the content that cannot be written |
| `-1` | The command line does not parse: an unknown option, an option of `config export` such as `--github-env` or `--mask`, an option without its value, an option that takes a value given twice (`--format env --format yaml`), or `--version abc`. Shells on Linux and macOS show `255` |
| `44` | The API refused the read (`401`, `403`) |
| `3` | The service failed (`5xx` but `501` and `505`, `408`, `429`) or could not be reached; a retry may help |
| `1` | A crash of the tool |

### Export to GitHub Actions

`sform story config export <key>` hands a resolved configuration to a CI job. It always reads the resolved configuration and always masks. With `--github-env` it exports the configuration into the environment of a GitHub Actions job: every value becomes a variable with its `env` name in `GITHUB_ENV`, which the runner reads after the step. With `--export` it writes the configuration to a file. Like the options of [Read a configuration](#read-a-configuration), the command needs a `sform` packed from the repository until a release has it. The [GitHub Action](/cli/github-action) installs `sform` and runs this command in one step, and shows how to pack it.

``` text
sform story config export <key> [--github-env] [--mask bound|all] [--prefix <PREFIX>]
                                [--allow-unprefixed] [--allow-unresolved]
                                [-e|--export <file> [-f|--format env|flat|properties|yaml|json]]
```

| Option | Meaning |
|---|---|
| `--github-env` | Append every value to `GITHUB_ENV` as a variable with its `env` name. Needs `--prefix` or `--allow-unprefixed`, and a step of a GitHub Actions job (`GITHUB_ENV` set) |
| `--mask bound\|all` | `bound`, the default, masks the values that bindings produced, `all` every string and number; see **Masking** below |
| `--prefix <PREFIX>` | A prefix before every variable name, for example `APP_` (an ASCII letter, then ASCII letters, digits and `_`): for `--github-env`, and for an `--export` file in `env` |
| `--allow-unprefixed` | Let `--github-env` write the names of the configuration without a prefix |
| `--allow-unresolved` | Export binding expressions that were not resolved as they are, instead of refusing |
| `-e\|--export <file>` | Also write the content alone to this file. It is replaced without asking, and on Linux and macOS it is readable and writable by its owner alone (mode `0600`) from the moment it exists, as for `story config` |
| `-f\|--format` | The format of the `--export` file: `env`, the default, `flat`, `properties`, `yaml`, or `json` for the content of the model; it needs `--export`. Without `--format` the file is `env`: an `--export` file of the old `story config --mask`, which was JSON, now needs `-f json` |

The command needs a target: `--github-env`, `--export`, or both; `--mask` alone only prints the masks. `--resolved` and `--content-only` are implied, so `story config export` takes neither, nor `--version`. Standard output holds only the `::add-mask::` commands, every message of the command goes to standard error as one line, and the content is written as UTF-8 without a byte order mark and with LF line ends. Parsing errors, sign-in failures, refusals of the API (`401`, `403`) and crashes are still printed to standard output; they end with a non-zero exit code before anything reaches `GITHUB_ENV` or the `--export` file. `export` is a subcommand of `config`, so `sform story config export` never reads `export` as a key, as with `set` or `versions`; an annotation key has at least two segments anyway.

``` yaml
# GitHub Actions: the later steps read APP_DB__HOST, APP_DB__PASSWORD, …
# A federated machine, the recommendation; the job needs permissions: id-token: write
- run: sform story config export exe.northwind.invoicing.production --github-env --prefix APP_
  env:
    STORYTELLER_ENDPOINT: https://api.2s.42for.net/api
    STORYTELLER_PROJECT: acme.billing
    STORYTELLER_CLIENT_ID: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07   # the id of the machine
- run: dotnet run --project src/Billing   # AddEnvironmentVariables("APP_")
```

In one run, with one resolved and one effective read, `sform`:

1. checks the variables, and writes nothing when a name or a value is refused (see below);
2. writes the `::add-mask::` commands to standard output, before any value reaches `GITHUB_ENV` or a file;
3. appends every variable to `GITHUB_ENV` as `NAME<<ghadelimiter_…`, the value, and the delimiter, with one random delimiter that no value contains, so a value with quotes or line breaks arrives as it is; when an earlier command left the last line of the file without its line break, `sform` ends that line first;
4. writes the `--export` file, when it is given;
5. writes a summary to standard error: the names of the variables, how many values it masked, and the names it did not mask because they are shorter than four characters.

| Exit code | When |
|---|---|
| `0` | The configuration was exported |
| `2` | Nothing was written: an invalid key, format, mask or prefix; no target; options that do not go together (`--format` without `--export`, `--prefix` with neither `--github-env` nor an `--export` file in `env`, `--github-env` with neither `--prefix` nor `--allow-unprefixed`, `--allow-unprefixed` without `--github-env`); `--github-env` outside a GitHub Actions job; a configuration that does not exist; a request the API rejects (`400`, `409`, `412`); a document the format cannot write; a binding that cannot be evaluated (`422`); withheld secrets, unresolved bindings and refused variables. Also `GITHUB_ENV` or an `--export` file that cannot be written: the masks are printed by then, and when the `--export` file fails, `GITHUB_ENV` was already appended |
| `-1` | The command line does not parse: an unknown option, an option of `story config` such as `--resolved` or `--content-only`, an option without its value, or an option that takes a value given twice. Shells on Linux and macOS show `255` |
| `44` | The API refused a read (`401`, `403`) |
| `1` | Another failure of the API (`500` and the other statuses), or a crash |

**What later steps see.** A variable in `GITHUB_ENV` reaches every later step of the job, actions of other authors included, and the log prints it in the `env:` block of every such step; only masked values are hidden there. Export what the job needs: a prefix keeps the names apart, `--mask all` hides every string and number, and `--export` to a file under `$RUNNER_TEMP` without `--github-env` keeps the values out of the environment of the other steps.

**Names.** The names come from the configuration, so whoever edits the configuration could steer the later steps: `PATH`, `NODE_OPTIONS`, `LD_PRELOAD` or `RESTORESOURCES` change which tools run and where they get packages. `--github-env` therefore needs `--prefix`, for example `APP_`, or `--allow-unprefixed` for a job where the people who edit the configuration may steer the job anyway. Either way, names that the runner reserves or that change how later steps or their tools run are refused, compared without regard to case and with the prefix. No such list is complete (MSBuild reads every variable as a property), which is why the prefix is required.

::: details The refused names
`NODE_OPTIONS`, `PATH`, `HOME`, `SHELL`, `ENV`, `BASH_ENV`, `ZDOTDIR`, `XDG_CONFIG_HOME`, `CDPATH`, `IFS`, `PS0`, `PS1`, `PS2`, `PS4`, `PROMPT_COMMAND`, `SHELLOPTS`, `BASHOPTS`, `GLOBIGNORE`, `CLASSPATH`, `CC`, `CXX`, `MAKEFLAGS`, `JAVA_TOOL_OPTIONS`, `_JAVA_OPTIONS`, `JDK_JAVA_OPTIONS`, `JAVA_OPTS`, `MAVEN_OPTS`, `GRADLE_OPTS`, `SBT_OPTS`, `PYTHONPATH`, `PYTHONSTARTUP`, `PYTHONHOME`, `PERL5OPT`, `PERL5LIB`, `PERLLIB`, `RUBYOPT`, `RUBYLIB`, `NODE_PATH`, `NODE_EXTRA_CA_CERTS`, `NODE_TLS_REJECT_UNAUTHORIZED`, `LUA_INIT`, `RUSTC_WRAPPER`, `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY`, `NO_PROXY`, `SSL_CERT_FILE`, `SSL_CERT_DIR`, `REQUESTS_CA_BUNDLE`, `CURL_CA_BUNDLE`, `GOFLAGS`, `GOPROXY`, `GONOSUMDB`, `GOSUMDB`, `GOINSECURE`, `RESTORESOURCES`, `KUBECONFIG`, `PATHEXT`, `COMSPEC`, `PSMODULEPATH`, `GCONV_PATH`, `LOCPATH`, `HOSTALIASES`, `OPENSSL_CONF`, `OPENSSL_ENGINES`, `OPENSSL_MODULES`, `PYTHONUSERBASE`, `PYTHONBREAKPOINT`, `PHPRC`, `PHP_INI_SCAN_DIR`, `GEM_HOME`, `GEM_PATH`, `GEMRC`, `RUBYGEMS_GEMDEPS`, `BUNDLER_SETUP`, `BUNDLE_GEMFILE`, `BUNDLE_PATH`, `BUNDLE_CONFIG`, `BUNDLE_APP_CONFIG`, `BUNDLE_USER_CONFIG`, `BUNDLE_USER_HOME`, `BUNDLE_USER_PLUGIN` and `COR_ENABLE_PROFILING`, and every name that starts with `GITHUB_`, `RUNNER_`, `ACTIONS_`, `INPUT_`, `STATE_`, `LD_`, `DYLD_`, `BASH_FUNC_`, `DOTNET_`, `COREHOST_`, `CORECLR_`, `COR_PROFILER`, `COMPLUS_`, `MSBUILD`, `NUGET_`, `NPM_CONFIG_`, `YARN_`, `BUN_`, `DENO_`, `PIP_`, `BUNDLE_MIRROR__`, `CARGO_`, `DOCKER_`, `GIT_`, `STORYTELLER_` or `SFORM_`.
:::

`sform` also refuses a value with the character U+0000, a variable longer than 32,767 characters as `NAME=value` (the limit of Windows), and variables of more than 512 KiB together.

**Masking.** `--mask bound`, the default, masks the values that bindings produced. The resolved read does not say which values are secret, so `sform` compares it with the effective configuration: a string or a number is masked when its path has no value in the effective configuration, or another one. When the two reads return different versions, or the effective read fails, every string and number is masked, and the summary says why. Booleans and empty or blank values are never masked. Under `bound`, a value shorter than four characters is not masked either, as masking `1` or `on` would hide those characters everywhere in the log; the summary names it. `--mask all` masks every string and number, whatever its length. A value with line breaks gets one mask for the whole value and one for each of its lines, whatever their length. The runner also hides a few encodings of a masked value, its JSON escape among them, which is how `flat` and the JSON content write it; with `--export` in `properties`, `env` or `yaml`, a masked value whose text in the file is neither gets one more mask for that text, such as `P\u00E4ss` for `Päss` in `properties`.

`bound` is a heuristic. It also masks the public values that bindings produced; it cannot recognise a secret stored as a plain value in a configuration (use `--mask all`, or keep secrets as secret key/values or vault references); and it masks a secret that a binding put into a longer string only as that whole string.

**Secrets need more than a credential.** The machine needs the scope `Secrets.Read`, and the project must give its secrets to this kind of machine. By default, every machine with the scope gets them:

``` bash
# an API-key machine: a new project enables this kind already
sform account machine create -r --scope secrets-read -k api-key -a exe.northwind.invoicing.production

# a federated machine for GitHub Actions: no key to store
sform account machine machine-auth -k api-key -k federated    # the kinds the project uses, and federated; add -l to keep a lifetime of its own (Administrator)
sform account machine issuer set github --issuer https://token.actions.githubusercontent.com --require-claim repository_owner_id=65
sform account machine create -r --scope secrets-read -a exe.northwind.invoicing.production --issuer github \
  --audience https://api.2s.42for.net/api/v1/acme/billing/access/token \
  --subject repo:acme@65/billing@74:environment:production --claim repository_id=74
```

[Set up a federated machine](/cli/github-action#set-up-a-federated-machine) explains each step, where the two ids come from, and the same steps in the admin UI. [Secrets need more than a credential](/cli/github-action#secrets-need-more-than-a-credential) shows how to store a secret and use it in a configuration.

**Which machines get secrets.** An Administrator can limit the secrets of a project to some kinds of machines, in the admin UI (**Settings → Secrets → Only these machines get secrets**) or with `sform story kv policy set --secrets-for`: `federated` for federated machines, `certificate` for machines with a certificate, both (`certificate,federated`), or `any` for every machine whose scopes allow it, the default. The setting holds for reading and writing secrets, and for every machine of the project, not only the machine of the job. People are never affected. `sform story kv policy` prints it. The command refuses to add a kind that the project does not enable or the platform does not offer. A platform from before this setting stores no limit in a project without a stored policy; the command says so and fails. When the last kind the setting names is turned off, the secrets stay closed until an Administrator changes the setting. The older option `--require-mtls true|false` stays for scripts and cannot be used together with `--secrets-for`.

Without `Secrets.Read`, or with a machine the project leaves out, the export stops with exit code `2` on the withheld secrets, or on the expressions of the bindings that were not resolved; `--allow-unresolved` exports such expressions as they are.

**Which kinds of machines work.** `sform account machine machine-auth` prints the kinds the project enabled. Two lines appear only when something else decides. `Turned off` names the kinds that the platform doesn't offer now: the project keeps them, whether `-k` names them or not, and has them again when the platform turns them on. `Not in the plan` names an enabled kind that the plan of the organization no longer includes, with until when its machines work. After that, the API refuses them with `403` and `FeatureNotInPlan`, and `sform` prints why. New machines of such a kind are refused at once.

**Set up a certificate machine.** This works only where your deployment offers certificates: its API sits behind a front end that forwards them. `sform account machine create` without `-k` creates the default kind of the project, which is an API key unless an Administrator changed it. So a certificate machine takes `-k certificate`, and an Administrator enables the kind for the project first: `sform account machine machine-auth` prints the policy, and with `-k` it sets the whole policy, so name the kinds it printed, the default kind first, add `-k certificate`, and add `-l` when the project has a certificate lifetime of its own. A user with the `ContributorWithSecrets` role then creates the machine, with a [recent sign-in](#sign-in). `machine create` prints the password of the certificate once. The repository keeps the password as the secret `STORYTELLER_CERTIFICATE_PASSWORD`, and the file, in base64 on one line, as `STORYTELLER_CERTIFICATE_BASE64`:

``` bash
sform account machine machine-auth                              # the enabled kinds, the default kind and the lifetime
sform account machine machine-auth -k api-key -k certificate    # the kinds it printed, and certificate
sform account machine create -r --scope secrets-read -k certificate -o storyteller.pfx
```

Upload only once `machine create` succeeded (exit code `0`) and printed the password. Any other exit code, such as `44` for a sign-in that is not recent, leaves no new certificate, and a `storyteller.pfx` left from before is not it: sign in again and run `machine create` again first.

``` bash
base64 -w0 storyteller.pfx | gh secret set STORYTELLER_CERTIFICATE_BASE64
gh secret set STORYTELLER_CERTIFICATE_PASSWORD                  # paste the password that machine create printed
rm storyteller.pfx
```

The certificate expires after the certificate lifetime of the project, or after the days that `-l` of `machine create` gives. Before then, the two secrets need a new certificate and its password.

`--export` without `--github-env` writes only the masks and the file, `env` unless `--format` says otherwise, for a job that keeps the configuration in a file for the one step that needs it:

``` yaml
- run: sform story config export exe.northwind.invoicing.production -e "$RUNNER_TEMP/billing.env"
- run: docker compose --env-file "$RUNNER_TEMP/billing.env" up --detach
```

## Start an app with its configuration

`sform run <key> -- <command>` starts a program with the resolved configuration of the key as environment variables. No file is written, and no value is printed. The program can be anything that reads variables: Node, Python, Go, PHP, a script. The [guide for Node and Python](../platform/documentation/node-python.md) shows it step by step.

``` bash
sform run exe.northwind.invoicing.production -- npm run dev
sform run exe.northwind.invoicing.production --prefix APP_ -- python main.py
```

``` text
sform run <key> [--prefix <PREFIX>] [--override] [-p <organization>.<project>] [-v <view>] -- <command> [arguments]
```

| Option | Meaning |
|---|---|
| `--prefix <PREFIX>` | A prefix before every variable name, for example `APP_` (an ASCII letter, then ASCII letters, digits and `_`) |
| `--override` | Let the configuration replace a variable that is set already |
| `-p`, `-v` | The project and the view, as for every command |

The options of `sform` stand before `--`, and everything after it belongs to the command. PowerShell drops the first `--` for programs that npm installs, and the command starts all the same: the first word that is no option of `sform run` begins it. An option that `sform run` does not know, in that place, is an error.

**Names.** The variables have the names of the `env` format, as in [Read a configuration](#read-a-configuration): `db.host` becomes `DB__HOST`, and `db.hosts[0]` becomes `DB__HOSTS__0`. Values are the plain text, without quotes. A name with a `-` or a `.` in it reaches your program too, but a shell such as `sh` cannot read it, and some drop it.

**A variable that is set already keeps its value.** So `PORT=4000 sform run … -- npm run dev` works as you expect. `sform` names each variable whose value differs; `--override` lets the configuration win.

**It starts everything or nothing.** `sform` starts no program with a part of its configuration. It says why on standard error, ends with "Nothing was started." and the exit code, when:

- the platform withholds the secrets that the configuration has: the message says why and what helps, for example a [recent sign-in](#sign-in). A configuration without secrets starts, unless an object binding (`$binding`) in it gets a binding that may be a secret: `sform` cannot tell what became of it. That is any binding but a field of an annotation (`@annotation("/tier")`) or a copy of a plain value (`@config("/db/host")`), and with these too when the result has an `@` in it, or goes into another object binding. A withheld secret inside a longer expression, such as `@[Password=@db.password]`, fails the read itself, and the message names its path, not the reason;
- a binding was not resolved. Either its key/value pair does not exist, or it is a secret that you may not read: a user needs the `ContributorWithSecrets` role, a machine the scopes `Configuration.Read` and `Secrets.Read`. Or `@config` points at a value that is a binding itself: it copies the expression, not the result, so repeat the binding there. Unlike `config export`, no option turns this off. A text that only looks like a binding, such as `@acme`, is written `@[\\@acme]` in the JSON of the configuration. When an object binding took the expression apart, `sform` may not recognize what is left of it;
- a variable would change how programs start or what they load, such as `PATH`, `NODE_OPTIONS` or `LD_PRELOAD`: the people who edit a configuration should not choose what runs on your machine. These are [the refused names](#export-to-github-actions) of `--github-env`, except the ones that only GitHub's runner reads (`GITHUB_`, `RUNNER_`, `ACTIONS_`, `INPUT_` and `STATE_`). `ENV` may be a word of letters, digits, `-` and `_`, such as `production`, unless the folder in which you run `sform` has a file of that name. Anything else in it is refused, because an interactive `sh` runs the file and the commands that `ENV` names. A command that goes to another folder and starts an interactive `sh` there can still find such a file. No such list is complete, so `--prefix`, which gives every variable another name, is the way to be sure when you don't trust everybody who edits the configuration;
- a name cannot be a variable: it has other characters than ASCII letters, digits, `.`, `-` and single underscores, or does not start with a letter; or two names differ only in case, as both would be the same variable in upper case;
- a value contains the character U+0000, or is longer than 32,767 characters as `NAME=value`, the limit of Windows.

A configuration without values starts the program, and `sform` says that it was empty.

**Output and input.** Standard input, output and error belong to the program. Every message of `sform` goes to standard error, with names and paths and never a value, so `sform run … -- node report.js > report.json` gets the report alone.

**Stopping.** Ctrl+C reaches your program, and `sform` waits for it to end. On Linux and macOS `sform` also passes on `SIGTERM` and `SIGHUP`, as a container or a service manager sends them. Without a terminal it passes on `SIGINT` and `SIGQUIT` too; in a terminal, your program gets those itself. So to stop `sform` in a terminal from another place, use `kill <pid>` and not `kill -INT <pid>`, which `sform` takes for the Ctrl+C that your program got too. When input, output and errors are all redirected in a terminal, or a tool such as `concurrently` pipes them, `sform` cannot see the terminal and passes Ctrl+C on as well, so your program may get it more than once. When something ends `sform` by force, as the stop button of an editor may do, your program ends with it on Windows. On Linux and macOS (`kill -9`) it goes on, and you have to stop it yourself.

| Exit code | When |
|---|---|
| The code of the program | The program was started. On Linux and macOS it is 128 plus the number of the signal that ended it |
| `2` | Nothing was started: an invalid key or prefix, no command, a program that is not on the `PATH` or cannot be started, a configuration that does not exist, a binding that cannot be evaluated, or one of the refusals above |
| `3` | Nothing was started: the service failed or could not be reached, or the configuration changed while `sform` read it. A retry may help |
| `40` | Nothing was started: you pressed Ctrl+C before the program ran |
| `44` | Nothing was started: the sign-in failed, or the API refused the read (`401`, `403`) |
| `-1` | Nothing was started: the command line does not parse. Shells on Linux and macOS show `255` |
| `1` | Nothing was started: a crash of `sform` |

Your program may use the same codes. "Nothing was started." on standard error tells them apart, unless your program calls `sform run` itself: the text can then be from that call.

::: tip Good to know
- `sform` reads the configuration once, at the start. Restart the program to get a change.
- The program gets the whole environment of `sform`, a machine's `STORYTELLER_*` credentials included.
- "No file" is about `sform`. The program, or what it starts, can still print its variables or write them down, and other programs of your user can read the environment of a running one.
- To use a variable on the command line, start a shell: `sh -c 'echo "$LOG__LEVEL"'`, or `cmd /v:on /c "echo !LOG__LEVEL!"` on Windows. Without it, your own shell fills in the variable before `sform` starts. For `cmd` itself a value longer than 8,191 characters is empty; a program that it starts gets the whole value.
- On Windows, `npm`, `npx` and other `.cmd` files work as they are.
:::

## Write a configuration

`sform story config set <key>` merges a document into the stored content of the configuration of an annotation; with `--replace` the document replaces the content. The document comes from a JSON file (`-i`) and from inline properties (`-x path=value`), in this order. `sform story template set <type>` takes the same `-i`, `-x` and `--replace` for the template of a type.

::: warning
The paths of `-x` are newer than the `sform` on NuGet, which stores `-x db.port=5432` as a top-level property named `db.port`, and `-x "hosts[0]=a"` as one named `hosts[0]`, without an error. Until a release has them, install a `sform` packed from the repository, as [Until sform is published](/cli/github-action#until-sform-is-published) shows.
:::

``` text
sform story config set <key> [-i|--import <file>] [-x|--properties <path=value> ...] [--replace] [-f|--force]
```

``` bash
sform story config set exe.northwind.invoicing.production -x "db.host=sql.example.com" -x "db.port=5432"
sform story config set exe.northwind.invoicing.production -x "Logging.LogLevel['Microsoft.AspNetCore']=Warning"
sform story config set exe.northwind.invoicing.production -i invoicing.json -x "hosts[0]=a" -x "hosts[1]=b" --replace
```

**The path.** The name before `=` is a path, written as the errors of `sform` and of the API write paths:

| Step | Written | Example |
|---|---|---|
| A name of ASCII letters, digits, `_` and `-` that starts with a letter or `_` | `.name`; the first step without the dot | `db.port` |
| Any other name | `['name']`; inside, `\'` is a quote and `\\` a backslash | `Logging.LogLevel['Microsoft.AspNetCore']`, `['$schema']` |
| An item of an array | `[index]` | `hosts[0]`, `list[1].name` |

- The values are written one by one, in the order of the command line, over the `-i` file, and the objects and arrays on the way are created: `-x db.host=x -x db.port=5432` sets `{ "db": { "host": "x", "port": 5432 } }`.
- The value is the rest of the argument after the `=` that ends the path, so `-x "['a=b']=c=d"` sets the name `a=b` to `c=d`. `true` and `false` become booleans and numbers become numbers, as before.
- An index names an existing item, which it replaces, or the next one, which it appends: `-x "hosts[0]=a" -x "hosts[1]=b"` builds `["a", "b"]`.
- A path from an error, such as `$.Logging.LogLevel['Microsoft.AspNetCore']`, can be given as it is, `$` included; in bash and zsh, a path that starts with `$[` is given without its `$` (see **Shells**). Inside the quotes, `\n`, `\r`, `\t` and `\uXXXX` are read as errors print them (a `#` is printed `\u0023`), so a backslash of a name is always written `\\`.

**Errors.** When a value cannot be set, `sform` sends nothing, writes one line to standard error and ends with exit code `2`. The line names the inline property, its character or its path, never a value. A value cannot be set when:

- the path is not valid, or no `=` follows it;
- the path goes through a value that is not an object or an array, `-x a=1 -x a.b=2`, also when `a` comes from the `-i` file; or it uses an object as an array, or the other way round;
- an index is past the end of the array: `-x "hosts[1]=b"` without `hosts[0]`;
- the path starts with an index, or holds an empty name, `['']`.

**What the API does with the document.** Without `--replace`, the API merges the document into the stored content: objects merge, arrays are joined (an item that is already there is not added again), and `null` never erases. The checks above see the document that `sform` builds, not the stored content. So:

- `-x "hosts[0]=x"` adds `x` to a stored `hosts` array rather than replacing its first item, and `-x "list[0].name=n"` adds the item `{ "name": "n" }`;
- a value of another kind replaces the stored one: `-x db.port=5432` over a stored text `db` stores `{ "db": { "port": 5432 } }`.

To change the items of a stored array, write the whole content with `-i <file> --replace`, or use `sform story config edit` or `sform story config patch`.

**Shells.** Quote every `-x` argument:

- **bash and zsh:** use double quotes. Inside them, write `\$` for a `$` of a name, as in `"retries['\$binding']=jlogic"`, and `\\\\` for the `\\` of a name, and give a path from an error that starts with `$[` without its `$`, as `"['my.key'].x=1"`: `"$[…"` is arithmetic expansion there, while `"$.db.port=1"` passes as written. zsh stops on an unquoted `hosts[0]=a`, which it reads as a pattern.
- **PowerShell:** a `$name` inside double quotes is a variable. Use single quotes, with the quotes of `['…']` doubled: `'retries[''$binding'']=jlogic'`.
- **GitHub Actions:** write the command in a `run: |` block, where a `#` or a `: ` does not end it.

An unquoted `a['b.c']=1` reaches `sform` as `a[b.c]=1`, and an expanded `$binding` leaves `['']`; the errors of both say so.

**Changed.** The name of `-x` used to be a top-level property as written. Now a name that is not plain (with a dot, a space, `:`, `$`, a leading digit or `-`, or a letter outside ASCII) is written `['name']`, and an empty name is refused: `-x "['a.b']=1"` sets the property `a.b`, as `-x a.b=1` did before. The `IConfiguration` spelling `-x "Logging:LogLevel:Default=Warning"` now fails; write `Logging.LogLevel.Default`. A name matches a property of the file in any case, as `IConfiguration` keys do, and keeps the spelling of the file. A date-like value of `-x` becomes a date, while one of the `-i` file stays its text.

**Patch and edit.** `sform story config patch <key>` applies a JSON Patch, from `-i <file>` or from the changes made in the editor, and `sform story config edit <key>` replaces the stored content with what you saved in the editor.

**Restore a version.** `sform story config restore <key> --version <n>` stores the content of version `n` as the new version of the configuration, whole and as it was stored: nothing is merged, and the history keeps every version. `sform story config versions <key>` lists the versions. It also brings back a configuration that `config delete` deleted. The content is checked against the schema, as any write, and `-f` stores it anyway. When `n` is the current version, or the current version has its content, nothing is stored and the command ends with `42`. A version that was never written or has expired ends with `2` and the error code `VersionNotFound`. `--version` has no short form, as `-v` is the view. This restores a version of a document, while `sform story restore <key>` restores a deleted annotation; that comes first, as a restore of a version of a deleted annotation ends with `2` and the error code `AnnotationDeleted`.

``` text
sform story config restore <key> --version <n> [-f|--force]
sform story template restore <type> --version <n>
sform story schema type restore <type> --version <n> [-f|--force]
sform story schema annotation restore <key> --version <n> [-f|--force]
sform story schema descendant restore <key> <type> --version <n> [-f|--force]
```

``` text
Restored v2 of the configuration for 'exe.northwind.invoicing.production' as v5.
v5 is already the current version of the configuration for 'exe.northwind.invoicing.production'.
v2 equals the current version v5 of the configuration for 'exe.northwind.invoicing.production'; nothing changed.
```

::: warning
The `restore` commands of `config`, `template` and `schema` are newer than the `sform` on NuGet, which ends them as an unrecognized command or argument, and they need an API that has the restore routes. Until a release has them, install a `sform` packed from the repository, as [Until sform is published](/cli/github-action#until-sform-is-published) shows.
:::

`template restore` and the three `schema … restore` commands work the same way for a template and for the schemas of a type, an annotation and a descendant type. A template has no schema, so it takes no `-f`; the `-f` of a schema stores it even when configurations in the view do not comply with it, which are listed otherwise. `sform story history <key>` shows the restore of a configuration as `Config restored`, with the change `config v5 from v2`, and the versions tables of `config`, `template` and `schema … versions` get a column `Restored from` when a listed version was restored.

A configuration has no custom properties or labels of its own: they belong to the annotation, and `sform story set <key> -c <name=value> -l <label>` sets them. Earlier versions of `config set` accepted `-c` and `-l` and sent nothing; they are now unknown options, which end the command with `-1`.

| Exit code | When |
|---|---|
| `0` | The configuration was stored, or a version restored as a new version |
| `42` | Nothing changed (`--replace`, `patch`, `edit` and `restore`) |
| `40` | You declined the confirmation of `patch` or `edit` |
| `43` | `patch` or `edit` without `-y\|--yes` and without a terminal, see [Run without a terminal](#run-without-a-terminal) |
| `2` | The content violates the schema, which lists the failing configurations; a file that is not a JSON object; `restore` without `--version`; a request the API rejects (`400`, `404`, `409`, `501`), for example a version that does not exist (`VersionNotFound`) or a deleted annotation (`AnnotationDeleted`); a `test` operation of a patch that fails (`412` `PatchTestFailed`) |
| `44` | The API refused the write (`401`, or `403` with its message, for example for a Reader or a machine without `Configuration.Write`) |
| `3` | The service failed (`5xx` but `501` and `505`, `408`, `429`) or could not be reached |
| `1` | The editor of `edit` or `patch` exited with a non-zero code |

## Project settings

The settings of a project say how clients show it: the names, colors and icons of its seven annotation types, its default time zone and its date format. They belong to the project and the API keeps them, so every member sees the same in `sform` and in [the admin UI](/platform/admin-ui). They are not your [Settings](#settings), the preferences in `sform.settings.json` that only you have. Two of those preferences, `output.projectSettings` and `output.icons`, decide whether and how your console shows the project settings (see [Turn them off](#turn-them-off)).

::: warning
`sform project` is newer than the `sform` on NuGet, which ends it as an unrecognized command, and it needs an API that has the settings routes. Until a release has it, install a `sform` packed from the repository, as [Until sform is published](/cli/github-action#until-sform-is-published) shows.
:::

``` text
sform project settings [-f|--format text|json] [-e|--export <file>]
sform project settings set [-i|--import <file>] [--replace]
                           [--type <type> [--clear] [--label <text>] [--plural <text>] [--color <name>] [--icon <name>]]
                           [--time-zone <iana-id>] [--date-format <format>]
                           [--expected-version <n>] [--dry-run]
sform project settings edit
sform project settings reset [--types] [--time-zone] [--date-format] [-y|--yes]
```

Each command acts on the project of `-p <organization>.<project>`, or else on the project that the other commands use without `-p`: the default project (see [Settings](#settings)), or the project of a machine (see [Sign in from a pipeline](#sign-in-from-a-pipeline)). The commands ignore `-v`, because the settings belong to the project, not to a view. Reading the settings needs the Reader role; a machine needs `Annotation.Read` or `Configuration.Read`. Changing them needs the Administrator role, and a machine can never change them. The four commands always read the settings from the API, never from the [cache](#the-cache).

**Read.** `sform project settings` prints a table of the seven types, with these columns:

- the code and the built-in name;
- the project's name and plural;
- the color and the icon.

After the table it prints the default time zone, the date format, the version and the last change (`Modified: 2026-11-15 14:02 by Ales Kobr`, or `Modified: never`). Values the project leaves at the built-in appearance or the defaults are dimmed:

- `—` where the project gives no name;
- the plural derived from the name (Job → Jobs, Policy → Policies, Batch → Batches);
- the built-in color and icon;
- `UTC (default)` and `yyyy-mm-dd (default)`.

In a console, a swatch `■` in the color stands before each color name, unless `NO_COLOR` is set. Each icon is listed by its name, such as `i-lucide-building-2`; where icons are shown (see **Icons** in [Where they show](#where-they-show)), its emoji stands before the name: `🏢 i-lucide-building-2`. With the output redirected to a file or a pipe, the table has neither swatches nor emoji.

- `-f json` writes the settings to standard output as the API answers them, with `Version` and `Modified`, for programs. A read that is refused or fails is reported on standard error, except a `401`.
- `-e <file>` also writes them to a file in the file shape (`"Format": "2s.project-settings.v1"`, without `Version` and `Modified`). That is the shape of a data set's `project-settings.json`, and `set -i` reads it back. Like `-e` of the other `get` commands, it asks before it replaces a file in a terminal, and rewrites the file without asking when there is no terminal.
- `-f yaml` or any other format ends with `2`: "Unknown format 'yaml'; use text or json."

**Change.** `sform project settings set` merges a change into the settings, as a JSON Merge Patch (`PATCH`). The change is the file of `-i` first, then the options. With `--replace`, the result replaces the settings instead (`PUT`): a type left out goes back to its built-in appearance, and a time zone or date format left out goes back to its default. So `set --replace --type exe --label Job` leaves the project with that one name and nothing else.

| Option | Changes |
|---|---|
| `-i\|--import <file>` | A settings file: the file of `-e`, the output of `-f json` (`Version` and `Modified` are ignored), or a data set's `project-settings.json`. Comments and trailing commas are allowed. `sform` checks the file by the rules before any call |
| `--type <type>` | The type that `--clear`, `--label`, `--plural`, `--color` and `--icon` change. Give its code (`sbt`) or its built-in name (`subject`, `unit of execution`, `UnitOfExecution`), in any case; a name the project gave the type is not accepted. One type per run; change more types at once with `-i` or `edit` |
| `--clear` | Removes the project's appearance of the type before the other options apply: `--clear` alone gives the type back its built-in appearance, and `--clear --label Firm` keeps only the name |
| `--label <text>` | The project's name of the type, e.g. `Company`, at most 40 characters |
| `--plural <text>` | The plural of that name, e.g. `Companies`, at most 40 characters; only with a name. Without it, clients derive the plural from the name |
| `--color <name>` | `red`, `orange`, `amber`, `yellow`, `lime`, `green`, `emerald`, `teal`, `cyan`, `sky`, `blue`, `indigo`, `violet`, `purple`, `fuchsia`, `pink`, `rose` or `gray` |
| `--icon <name>` | One of the 65 Lucide icons of the catalog, by its name (`i-lucide-building-2`) or its short name (`building-2`) |
| `--time-zone <iana-id>` | The default time zone, an IANA id such as `Europe/Prague` or `UTC`. A Windows name such as `Central Europe Standard Time` is refused |
| `--date-format <format>` | `yyyy-mm-dd`, `dd.mm.yyyy`, `dd/mm/yyyy`, `mm/dd/yyyy` or `d mmm yyyy` |
| `--expected-version <n>` | Saves only while the settings are at version `n` (sent as `If-Match`); otherwise nothing is written. Without it, the change applies to the settings as they are at that moment |
| `--dry-run` | Applies the change to the current settings by the rules of the API and shows it, without saving it |

- An empty value removes the setting. `--label ""` and `--plural ""` remove the name and the plural (a plural needs its name, so `--label ""` removes the plural too), `--color ""` and `--icon ""` restore the built-in color and icon, and `--time-zone ""` and `--date-format ""` restore `UTC` and `yyyy-mm-dd`.
- Values match in any case and are stored as the catalog spells them: `europe/prague` is stored as `Europe/Prague`, and `DD.MM.YYYY` as `dd.mm.yyyy`.
- After a save, the command prints the changes and "Saved the project settings, version 8.". When nothing changed, it prints "The project settings did not change; they stay at version 7.".
- `sform` checks the `-i` file and `--dry-run` by the rules itself, before any write; the API checks every other change. A refused value is named by its path, as in `! $.Types.sbt.Color: 'chartreuse' is not a color of the catalog; use one of red, orange, …`, and nothing is saved.

``` bash
sform project settings -p acme.billing
sform project settings -f json
sform project settings -e project-settings.json
sform project settings set --type sbt --label Company --plural Companies --color emerald --icon building-2
sform project settings set --type "unit of execution" --label Run
sform project settings set --time-zone Europe/Prague --date-format dd.mm.yyyy
sform project settings set --type sbt --clear
sform project settings set --date-format "d mmm yyyy" --dry-run
sform project settings set -i project-settings.json --replace --expected-version 7
sform project settings edit
sform project settings reset --types -y
```

**Edit.** `sform project settings edit` opens the settings in the file shape in your editor (see [Settings](#settings) for which editor). It checks what you saved by the same rules, shows the changes and asks before it saves them. It saves only while the settings are at the version it opened (`If-Match`). If someone changed them in the meantime, it prints "The project settings changed meanwhile; they are at version 9.".

In these cases `sform` keeps your edit in a file:

- your edit breaks a rule and you choose not to fix it in the editor, or the save fails, for example because the API refused it. `sform` prints the command that saves the file only while the settings are still at the version you opened: `sform project settings set -p <organization>.<project> -i "<file>" --replace --expected-version <n>`;
- the settings changed in the meantime (`412`). Saving your edit as it is would undo the other change, so `sform` does not offer it. Read the current settings with `sform project settings -e <file>`, which prints their version, merge your changes into that file, and save it with `set -i <file> --replace --expected-version <that version>`.

`edit` needs a terminal. With the input or the output redirected, it ends with `43` before the editor opens. Instead, export the settings with `-e`, which prints their version, change the file, and save it with `set -i <file> --replace --expected-version <that version>`.

**Reset.** `sform project settings reset` resets the settings to the defaults: the built-in names, colors and icons, `UTC`, and `yyyy-mm-dd`. `--types`, `--time-zone` and `--date-format` reset only those parts.

- The command shows the changes and asks first. `-y` resets without asking. Without a terminal and without `-y`, it ends with `43`.
- It resets only the version it read.
- Settings that are at the defaults already end with `42`.

| Exit code | When |
|---|---|
| `0` | The settings were shown or saved, or `--dry-run` showed a change |
| `42` | Nothing changed: the settings have the values of `set` or `edit` already (`--dry-run` too), or are at the defaults for `reset` |
| `40` | You declined the confirmation of `edit` or `reset` |
| `43` | `edit` with the input or the output redirected; `reset` without `-y` and without a terminal, see [Run without a terminal](#run-without-a-terminal) |
| `2` | Nothing was written: an unknown `--format`; `set` without a change, `--label`, `--plural`, `--color`, `--icon` or `--clear` without `--type`, or `--type` alone or with an unknown type; a file that does not exist, is not JSON or holds no valid settings; a value the rules refuse (locally, or the API's `400` `InvalidSettings`); settings that are not at `--expected-version`, or that changed during `edit` or `reset` (`412` `SettingsPreconditionFailed`); a project that does not exist, or an API without the settings routes (`404`) |
| `44` | The API refused (`401`, `403`): a change by a Reader or a Contributor ("No Administrator access to '`<organization>.<project>`'.") or by a machine ("Changing the project settings needs a user with the Administrator role."), or a read by a machine without `Annotation.Read` or `Configuration.Read` |
| `3` | The service failed or could not be reached |
| `1` | The editor of `edit` exited with a non-zero code |

### Where they show

Outside `sform project settings`, the settings change only what `sform` shows a person in a console:

| Where | Built-in | With the project's settings |
|---|---|---|
| The headers of `sform story` (the list) | `# Subjects`, `# Responsibilities`, … | `# Companies`: the project's plural, else its name made plural |
| The tags of `sform story -t` and `-b\|--tree-root` | `northwind [subject]`, dimmed | `northwind 🏢 [Company]`: the icon, then the project's name in the type's color; a status such as `[disabled]` stays dimmed |
| The `Type` column of `sform story deleted` | `Responsibility`, `UnitOfExecution`, … | The project's name in the type's color, after the icon |
| The `Source` column of `sform story config composition` | `template Unit` | `template Job` |
| The `Document` column of the result of `sform story import` | The type | The project's name of the type |
| Dates: the `When` of `story history`; the `Deleted` and `Purged on` of `story deleted`; the notices of a deleted annotation of `story get` and `story delete`; the `versions` of `story config`, `template` and `schema`; `story kv` (the list), `kv versions`, `kv recipients` and `kv audit`; the header of `story kv usage`; `story views list` and the dates of `story views delete` | `2026-11-15 14:02`, `2026-11-15` | `15.11.2026 14:02`, `15/11/2026`, `11/15/2026` or `15 Nov 2026` (English month names) |

- **Unchanged types.** A type the project leaves alone keeps its text, such as `[context]` or `Execution`. Once the project changes the name, color or icon of any type, every type shows a color and an icon: its own, or the built-in one where the project gives none. A project that sets only a date format changes only the dates.
- **Times.** Times stay in the local time of your computer, as `HH:mm`. Only `sform project settings` shows the default time zone; `sform` converts no time to it and writes it nowhere (`story set` sets no time zone).
- **What stays as it is.** The sentences, such as `No subject exists yet.` and the hint about the next page. The instants among the changes of `story history`. `story get`, which prints JSON. `story kv policy`, the dates of shared certificates, and the times of `account`, `machine` and the `Modified` line of `sform project settings`.
- **What the settings never change:**
  - what `sform` accepts: type codes and keys in arguments and options, `--tree-root subject|sbt|responsibility|rst`, the `--type` of `project settings set`, `-x` paths, input files, and dates in options;
  - help and error texts;
  - machine-readable output: `--format`, `--json`, `--content-only`, `-e` files, `story export`, `config export` and `kv export`;
  - any output without a console (see [Run without a terminal](#run-without-a-terminal)), and any output redirected to a file or a pipe, also from a terminal (`sform story -t > tree.txt`, `sform story history sbt.northwind | grep 2026`). There `sform` prints the built-in names and dates without colors and icons, byte for byte as before, and makes no request for the settings.

**Colors.** Tables use the nearest of the 16 console colors:

- red and rose: red;
- orange: dark yellow;
- amber and yellow: yellow;
- lime, green and emerald: green;
- teal: dark cyan;
- cyan and sky: cyan;
- blue: blue;
- indigo: dark blue;
- violet and purple: dark magenta;
- fuchsia and pink: magenta;
- gray: gray.

The tags of a tree use the admin UI's 24-bit colors when the terminal shows 24-bit color: `COLORTERM` is `truecolor` or `24bit`, or it is Windows Terminal (`WT_SESSION`). On Windows, the console must also accept escape codes. `NO_COLOR` with any value turns off the colors of the types: the tags are dimmed as before, and `project settings` shows no swatches. Other colors of `sform` stay.

**Icons.** `sform` shows each of the 65 icons of the catalog as an emoji. For example, `building-2` is 🏢, and the built-in icons of rst, unt, sbt, usg, cnt, exe and uxe are 🎯 📦 ☀️ 🔗 📚 ▶️ 💻. An emoji takes two cells, so in `auto` mode icons appear only when the output encoding is UTF-8 and the terminal is known to draw emoji two cells wide. On Windows, UTF-8 means the console code page 65001, set by `chcp 65001` or by `[Console]::OutputEncoding = [Text.Encoding]::UTF8` in PowerShell. The known terminals are:

- Windows Terminal (`WT_SESSION`);
- `TERM_PROGRAM` set to `vscode`, `iTerm.app`, `WezTerm`, `ghostty`, `Apple_Terminal` or `Hyper`;
- `TERM` set to `xterm-kitty`, `xterm-ghostty`, `wezterm`, `alacritty` or `foot`;
- GNOME Terminal and other VTE terminals (`VTE_VERSION`), and Konsole (`KONSOLE_VERSION`).

In other terminals, such as the classic Windows console host or an unknown terminal, icons are left out so the columns stay aligned. `SFORM_ICONS` or the preference `output.icons` overrides this, and the variable wins: `always` shows icons in any console, `never` in none, and `auto`, the default, detects the terminal. The same switches decide the emoji of the icons in the table of `sform project settings`. Output redirected to a file or a pipe never gets icons, not even with `always`.

### Turn them off

To see the built-in names and dates, without colors and icons, turn the project settings off:

- for one run, with `--builtin` (every command takes it);
- for a session, with `SFORM_PROJECT_SETTINGS=builtin`;
- for good, with `sform account settings set output.projectSettings builtin`.

When they are off, `sform` makes no request for them. The first switch that is set wins, in this order: `--builtin`, `SFORM_PROJECT_SETTINGS`, then the preference `output.projectSettings`. For example, `SFORM_PROJECT_SETTINGS=project` shows the project's settings although the preference says `builtin`. A value that is not one of a switch's values counts as not set. `sform project settings` always shows the stored settings.

``` bash
sform story -t --builtin
SFORM_PROJECT_SETTINGS=builtin sform story history sbt.northwind
SFORM_ICONS=never sform story -t
sform account settings set output.icons always
```

### The cache

A command that shows a type or a date reads the settings of the context's project once, after its own call of the API (`GET v1/{organization}/{project}/settings`). It keeps them in `project-settings.cache.json` next to `sform`, for the npm package and the builds without .NET in your `.42for.net` folder, or in `SFORM_HOME` when that is set (see [Where sform keeps its files](#where-sform-keeps-its-files)). The cache has an entry per API address and project, with the settings' ETag.

- For 10 minutes after a read, commands use the cache without a request. After that they ask again with `If-None-Match`, and an unchanged answer (`304`) keeps the cache.
- `set`, `edit` and `reset` write their answer into the cache, so your own changes show at once. A change by someone else shows after the next read that succeeds: within 10 minutes, or later when a read fails (see below). Delete the file to read the settings on the next command.
- If the read fails, the command shows the settings it read before, or the built-in names and dates when it has none; it prints no message and writes one debug line to the log. Failures include no answer within 2 seconds and an API that cannot be reached; a broken cache file counts as no cache, so the settings are read from the API. A refusal (`401`, or `403` for a machine without a read scope) or an older API without the route (`404`) always shows the built-in names. For a minute after a failure, commands make no request and show the same. A command never fails, and never changes its exit code, because of the settings.
- Without a console, with the output redirected to a file or a pipe, or with the settings turned off, no request is made.

## Delete an organization, a project or a view

An Owner deletes an organization or a project, and an Administrator of a project deletes one of its views. A deleted target is gone from every list and refused at once, and stays restorable until its purge starts, after the restore window of the deployment (14 days unless the deployment sets another); then the purge removes it in the background, for good. A delete, restore or purge needs a sign-in of the last minutes (see [Sign in](#sign-in)), and the lists of deleted targets are for users too: a machine only lists the views of a project, with the scope `Annotation.Read` or `Configuration.Read`.

``` powershell
sform account points delete acme.web                    # the preview, then type the key again
sform account points delete acme -y --purge-now --wait  # an organization with every project, purged at once
sform account points deleted                            # what you may still restore, and when the purge starts
sform account points restore acme.web
sform account points purge acme.web --wait              # skip the rest of the restore window
sform story views list --include-deleted -p acme.web
sform story views create preview -d "Next release" -p acme.web
sform story views delete preview -p acme.web
sform story views restore preview -p acme.web
```

- `delete` first prints what it removes, from the API's preview: for an organization every project in it, members or not, and the counts of views, annotations, configurations, public pairs, secrets, machines, members and pending invitations. Then it asks you to type the key (or the view's name) again, in any case; `-y` skips the question. It sends the key as the API stores it, in lower case, as the confirmation. The view `default` is never deleted: `sform` refuses it with `2` before any call.
- `delete` prints when the purge starts and the command that restores the target until then. `--purge-now` asks for the purge at once (it starts within a few minutes, never earlier than two minutes after the delete), and `purge` does the same for a target deleted earlier; once the purge starts, nothing can be restored.
- `--wait` (of `delete` and `purge`) reads the deletion until the purge ends, at most `--timeout` minutes (60 by default): `0` when the target is purged, `40` when the purge is still running or the target was restored meanwhile, and `3` when the purge failed (the server tries it again, as the message says). Without a purge request, a purge that starts after the timeout is not waited for (`40`).
- `restore` brings the target back with everything in it while its purge has not started. An organization brings back its projects, but not those deleted on their own before it.
- The views commands work in the project of `-p`, `STORYTELLER_PROJECT` or your default project. The view is their argument; `-v`, when given, has to name the same view, or the command ends with `2` before any call.
- When the deleted project, or a project of the deleted organization, is your default project, `delete` clears it from your settings; when the deleted view is the default view of your default project, `story views delete` sets the view back to `default` (see [Settings](#settings)).

Any other command that reaches a deleted organization, project or view ends with `2`, the server's message and its error code (`OrganizationDeleted`, `ProjectDeleted` or `ViewDeleted`), and the command that restores the target, e.g. "An Owner can restore it with 'sform account points restore acme.web' until 2026-12-20 10:00."; it never reads as a missing key. The refusals of the commands above print what helps too: `DeletionInProgress` (the purge has started), `ExhibitionInUse` (the deployment shows the target as its exhibition), `DefaultViewProtected`, `ConfirmationRequired` and `TargetNotDeleted` (a purge of a target that is not deleted).

## Run without a terminal

`sform` never waits for an answer that cannot come. When its standard input is redirected, as in a pipe, from a file, in a CI job or in a script started by another program, a command that would ask something stops instead: it writes what it would have asked and the option that answers it to standard error, and ends with an exit code.

| Command | Asks for | Without a terminal | Exit code |
|---|---|---|---|
| `sform account` | the organization, when you belong to several | pass `-o` (`--organization`) with its id | `2` |
| `sform account set` | the default project | pass `-p` (`--projectKey`) with `<organization>.<project>` | `2` |
| `sform account points get`, `grant`, `revoke` | the access point | pass `-p` (`--pointKey`, `--point`) | `2` |
| `sform story set` | what happens to deleted annotations | pass `--restore-deleted` or `--recreate` | `2` |
| `sform story kv set` | the value of a secret | pass `--stdin`, `-i` (`--import`) with a file, or the value | `2` |
| `sform account machine renew -c` | the password of the certificate | pass `--password-stdin` and the password as the first line of standard input (an empty line for none) | `2` |
| `sform story delete --permanent`, `story kv delete --permanent`, `story kv purge`, `story kv import`, `story kv recipients remove` | a confirmation | pass `-y` (`--yes`); `kv import` also takes `--dry-run` | `43` |
| `sform story config patch` | a confirmation of the patch | pass `-y` (`--yes`) | `43` |
| `sform story config edit`, `template edit`, `schema type edit`, `schema annotation edit`, `schema descendant edit` | a confirmation of the changes | pass `-y` (`--yes`) | `43` |
| `sform project settings reset` | a confirmation | pass `-y` (`--yes`) | `43` |
| `sform account points delete`, `account points purge`, `story views delete` | the key, or the view's name, typed again; `purge` asks only while the target can still be restored and nobody asked for its purge | pass `-y` (`--yes`) | `43` |
| `sform project settings edit` | the edit and the confirmation of the changes; it also stops when only the output is redirected | export the settings with `sform project settings -e <file>`, which prints their version, change the file, and save it with `sform project settings set -i <file> --replace --expected-version <that version>` | `43` |
| `sform account register`, `sform account points create`, `sform assist` and `assist key` | names and choices without options | run them in a terminal | `43` |

A missing value ends with `2`, as when it is missing on the command line; a confirmation, or a command that needs a terminal, with `43`. A command still checks what comes before its question and ends with that code: `sform account register` of a registered user says so and ends with `0`, `account points delete` and `story views delete` print the preview first (a target that does not exist ends with `2`), `account points purge` of a target that is not deleted ends with `2` and of a purged one with `42`, `story kv import` with nothing to change and `story config patch -i` with an empty patch end with `42`, and an unknown key or a missing file with `2`; `story kv import` shows its plan before it stops. The edit commands, and `story config patch` without `-i`, stop before the editor opens, so no edit is lost to a question nobody can answer. An edit command without a configured editor (and without `$VISUAL` or `$EDITOR`) stops with `43` too and names `sform account settings editor` to set one. `-e` of a `get` command rewrites an existing file without asking. Standard input is read only where an option asks for it (`--stdin`, `--password-stdin`); `sform run` leaves it to the program it starts.

Without any console at all, as when a program redirects standard input, output and error, `sform` writes its output as plain text: lines of at most `COLUMNS` characters (250 when it is not set), without trailing spaces.

With standard output redirected, `sform account` draws no QR code: the prompt is its address, its code and the expiry, as without a QR code (see [Sign in](#sign-in)).

### Output for scripts

These commands write their payload to standard output as it is, in UTF-8, without the margin and the line wrapping of the other output. A successful run writes nothing else there: its notes go to standard error, so a pipe or a redirect gets the payload alone, however long its lines are:

| Command | Standard output of a successful run | Standard error |
|---|---|---|
| `sform story config <key> --content-only` | The content, see [Read a configuration](#read-a-configuration) | The messages of the command, also of a failed run |
| `sform story kv export` without `-o` | The document in its format (`json`, `flat` or `env`), with LF line ends | The note on secrets without a value, which `flat` and `env` leave out |
| `sform story kv get <key> --value-only` | The value, and a line end | Nothing |
| `sform story schema type\|annotation\|descendant diff … --format unified` | The unified diff: `@@ -a,b +c,d @@` hunks of lines that start with `+`, `-` or a space, with LF line ends; nothing for a diff without changes | "No changes detected." |
| `sform project settings -f json` without `-e` | The settings as the API answers them, see [Project settings](#project-settings) | A refused or failed read, except a `401` |
| `sform run <key> -- <command>` | What the command writes, see [Start an app with its configuration](#start-an-app-with-its-configuration) | Every message of `sform`, also of a failed run, and what the command writes there |

Only the payload of a successful run is alone on standard output. A run that is refused or fails writes its message to standard output, as every other command does, and ends with a non-zero exit code (see [Exit codes](#exit-codes)): an unknown key or format, a refusal of the API, a value that cannot be decrypted. `config --content-only` is the exception: it writes its own messages to standard error, and only parsing errors, sign-in failures, refusals of the API (`401`, `403`) and crashes to standard output. `project settings -f json` also writes a refused or failed read to standard error, except a `401`, and `sform run` writes nothing of its own to standard output. `kv get --value-only` of a pair without a value, such as a secret without `--reveal`, prints "The value is a secret; add --reveal." or "The pair has no value." and ends with `44`. So a script checks the exit code before it uses what it captured:

``` bash
set -e
sform story kv export --format env > .env
TOKEN="$(sform story kv get api.token --reveal --value-only)"
sform story schema type diff exe 3 1 --format unified > exe.diff
```

### The device code for programs

A program that runs `sform account` and confirms the code itself, such as an automated test, sets `SFORM_DEVICE_CODE_OUTPUT=json`. The prompt is then also written to standard error as one JSON line, at once, before any other output of the prompt and before `sform` starts to wait:

``` json
{"userCode":"BCDF-GHJK","verificationUri":"https://auth.example.com/device","verificationUriComplete":"https://auth.example.com/device?user_code=BCDF-GHJK","expiresIn":599}
```

`verificationUriComplete` is `null` where the provider has no such address, and `expiresIn` is in seconds. Only the value `json`, in any case, turns it on; the text prompt stays the same either way.

## Exit codes

Every command ends with one of these codes. `sform run` is the exception: once it started your program, it ends with the code of the program (see [Start an app with its configuration](#start-an-app-with-its-configuration)). A refusal or a failure of the API is never a crash: `sform` prints the server's message and, when the response has one, its error code (`Error code: AccessDenied`), and ends with the code of the status. A refusal without a message of the server prints "You are not authorized to execute the command or you don't have access to requested resources.", any other status without one "The request failed with N Status.". `story export` and `story import` print the message of a refused start or download without the error code.

A feature that you can't use here has one of two codes, and `sform` adds a line on what helps, whatever the command. An import that is refused as a whole (`ImportInvalid`) names each such key with its reason:

- `FeatureNotOffered`: this platform doesn't offer it now. Its operator decides that, not your project.
- `FeatureNotInPlan`: the plan of your organization doesn't include it. An Administrator sees the plan with [`sform account points get`](#sign-in). Every plan includes machines with an API key and secrets of the level `Standard`.

| Exit code | When |
|---|---|
| `0` | Success |
| `-1` | The command line does not parse: an unknown command or option, or an option without its value. Shells on Linux and macOS show `255` |
| `2` | Wrong input: a value `sform` refuses before any call, a missing file or a file that is not a JSON object, a key, configuration or version that does not exist, or a request the API rejects (`400`, `404`, `409`, `412`, `413`, `422` and the other `4xx`), for example a key it cannot parse (`InvalidKey`), a certificate renewal before its window (`NotInRenewalWindow`), the revoke of a role lower than the member's (`ElevatedRole`) or a feature that the platform doesn't offer or the plan doesn't include (`FeatureNotOffered`, `FeatureNotInPlan`), `sform account register` when the agreements changed while it asked (see [Sign in](#sign-in)), and a deleted organization, project or view (`OrganizationDeleted`, `ProjectDeleted`, `ViewDeleted`), for which `sform` prints the command that restores it. Also a `501` or `505`, which no retry changes: a deployment without the feature, such as `story kv policy byok-setup` without a customer-managed key provider (`ProtectionNotConfigured`) |
| `3` | The service failed or could not be reached: a `5xx` but `501` and `505`, a `408` or `429`, a refused connection, a name that does not resolve, or a timeout. A retry may help. Also a purge that failed while `--wait` waited for it; the server tries it again |
| `40` | The command stopped before it finished: you declined a confirmation (also a no to the age in `sform account register`) or typed another key, a job of `story export` or `story import` outlasted the wait and continues on the server, or the purge of `--wait` outlasted `--timeout`, starts after it, or was undone by a restore |
| `42` | Nothing to do: no changes, or nothing to import or delete; `account points purge` of a target purged already |
| `43` | The command needs a terminal or a confirmation, see [Run without a terminal](#run-without-a-terminal); or your account is not registered yet (`account`, `account set` and the `account points` commands), run `sform account register` |
| `44` | Not authorized: the sign-in failed or was declined, or the API refused the request (`401`, `403`), also for a sign-in that is not recent enough (`StepUpRequired`, see [Sign in](#sign-in)), and for a machine of a kind that the plan no longer includes (`FeatureNotInPlan`) |
| `45` | A partial result, for example a bulk operation that skipped some keys |
| `1` | A crash of the tool, with the log file named in the output; a job of `story export` or `story import` that failed on the server, with its error; or an editor of an `edit` command (or of `config patch` without `-i`) that exited with a non-zero code |

## Where sform keeps its files

| File | Default location |
|---|---|
| `sform.settings.json` (the editor, the default project and the output switches, see [Settings](#settings)), the session (`authkit.cache`, or `msal.cache` for Entra ID) `telemetry.json` and `client-configuration.cache.json` (the settings that `sform` takes from the platform, see [Settings of the platform](#settings-of-the-platform)) | your `.42for.net` folder: `%LOCALAPPDATA%\.42for.net` on Windows, `~/.42for.net` elsewhere |
| `auth.discovery.json` (the sign-in settings of the server), `project-settings.cache.json` (the project settings that the console output last read, see [The cache](#the-cache)), `logs/`, and the `access.default.json` and `editor.config.json` of earlier versions, which are still read | next to `sform` itself, the folder of the tool; for the npm package and the builds without .NET your `.42for.net` folder, as above |

The log in `logs/` (`cli<date>.log`, one file a day) is for you and the support. It keeps the address of every request `sform` sends, with the names of the organization, project, view and key in its path (.NET hides the query), and a line for every failure `sform` reports (see [Error reports](#error-reports)): what happened, the command and the names of its options, the project and the view given with `-p` and `-v`, and the failure with its stack. The values of the other arguments and options, the secrets of the `STORYTELLER_*` variables, and whatever has the shape of a token, a key or a password never go into those lines: a value becomes `***`, a secret found by its shape `[Filtered]`. A failure a command handles itself, such as a key it refuses before any call, prints its message and leaves no line.

`SFORM_HOME` moves every one of them into one folder, so that two sessions, two default projects or two users can live side by side, each in its own folder. It must be an absolute path: a relative one, or a path to a file, stops every command with exit code `2` before anything is read or written. A folder that does not exist yet is created by the first command that writes to it. `app.config.json` stays next to `sform`, whichever way you installed it.

``` bash
export SFORM_HOME="$HOME/.sform/staging"
sform account
```

The session is encrypted for your user: with DPAPI on Windows, in the Keychain on macOS and with libsecret on Linux. The DPAPI file lives in the folder; a Keychain item or a libsecret entry does not, so with `SFORM_HOME` the item of the session is named after the folder, and each folder keeps a session of its own (without `SFORM_HOME` the names stay as they were, and so does your session). This holds for the AuthKit session; a deployment that signs in with Entra ID keeps sessions apart on macOS and Linux only with `SFORM_TOKEN_STORE=file`. A machine without any of them, such as a CI container without a keyring, sets `SFORM_TOKEN_STORE=file` next to `SFORM_HOME`: the session is then a plain file in `SFORM_HOME` (`authkit.cache.plaintext`, `msal.cache.plaintext`) that only your user may read, and `sform account` warns that it is in use. Treat that folder like a password and delete it when the job ends. Without `SFORM_HOME` the variable is ignored, and `sform account` says so; `file` is its only value.

| Variable | Effect |
|---|---|
| `SFORM_HOME` | The folder of every file `sform` writes, and of the session |
| `SFORM_TOKEN_STORE` | `file`: the session as a plain file in `SFORM_HOME`; ignored without `SFORM_HOME` |
| `SFORM_DEVICE_CODE_OUTPUT` | `json`: the device code prompt also as one JSON line on standard error |
| `SFORM_BROWSER`, then `BROWSER` | The program `sform account --browser` opens the sign-in page with, see [Sign in](#sign-in) |
| `SFORM_QR_CODE` | `never`: no QR codes in `sform account` (the sign-in page, and the admin UI for an account that is not registered); `auto`, the default, draws them in a terminal large enough, see [Sign in](#sign-in) |
| `SFORM_<section>__<key>` | A setting of `app.config.json` for this run, e.g. `SFORM_general__baseUrl` for the address of the API; it wins over the files. Because it decides where your sign-in goes, every command says on standard error when the API address (`general.baseUrl`) or a sign-in setting (`authentication.*`) comes from the environment |
| `COLUMNS` | The width of the output when `sform` has no console at all |
| `SFORM_PROJECT_SETTINGS` | `project` or `builtin`: whether the console output follows the project settings. It wins over `output.projectSettings`, see [Turn them off](#turn-them-off) |
| `SFORM_ICONS` | `auto`, `always` or `never`: the icons of the project's types in the console output. It wins over `output.icons`, see [Project settings](#project-settings) |
| `NO_COLOR` | Any value: no colors of the project's types and no QR codes of `sform account`; the other colors of `sform` stay |
| `DO_NOT_TRACK`, `SFORM_TELEMETRY_OPTOUT` | Turn telemetry and the error reports off, see [Telemetry](#telemetry) |

``` bash
# One run against the local API
SFORM_general__baseUrl=http://localhost:7071/api sform story -p acme.billing
```

An API that cannot be reached, a refused connection, a name that does not resolve or a request that times out, ends a command with exit code `3` and names the address `sform` called.

A build of `sform` from source (Debug) runs as `Development` and reads the user secrets of the CLI, unless `DOTNET_ENVIRONMENT` names another environment; a released `sform` always runs as `Production`.

## Telemetry

`sform` sends anonymous usage data to PostHog in the EU cloud: which commands run, how they end and how long they take. It sends one event per run, after the command has finished; for `sform run` when your program starts, with the time until then. The output and the exit code stay the same, the run waits for the event about two seconds at most, and an event that cannot be sent is dropped.

| Sent | Example |
|---|---|
| The command, by its full name, without arguments or option values | `sform storyteller kv get` |
| The outcome and the exit code | `success`, `0` |
| How long the run took, in milliseconds | `840` |
| The type of a failure, the reason of a failed sign-in, the HTTP status of a refused API call; never a message | `ApiException`, `403` |
| The version of `sform` and whether it is a release or a development build | `0.8.85-alpha+0cab16204f`, `Production` |
| The operating system, its architecture and the .NET version | `linux`, `X64`, `10.0.8` |
| Whether the run is in a CI pipeline, and whether it signed in as a machine | `true`, `false` |
| A random installation id | `3f1c2a9e5b7d4c119e0a2d4f6b8c1a07` |

Never sent: arguments, option values, the program that `sform run` starts and its exit code, error messages, names of organizations, projects, views or keys, addresses, file paths, your name or e-mail, the name of the machine, and tokens. The events create no person profile, and PostHog does not look up a location for them.

The installation id is a random number, not derived from the machine or your account. It is kept in `telemetry.json`, next to the stored session: in `%LOCALAPPDATA%\.42for.net` on Windows and in `~/.42for.net` elsewhere, so it survives tool updates, or in `SFORM_HOME` when it is set. On the first run `sform` creates it and prints a notice to standard error. When `sform` reports a failure to Sentry, the report carries the same id (see [Error reports](#error-reports)).

Set `DO_NOT_TRACK` or `SFORM_TELEMETRY_OPTOUT` to `1`, `true`, `yes` or `on` to turn telemetry off. `DO_NOT_TRACK` is honoured by other tools too, `SFORM_TELEMETRY_OPTOUT` only by `sform`. With telemetry off, `sform` sends nothing, neither usage data nor error reports, and creates no id.

``` powershell
# This session only
$env:DO_NOT_TRACK = "1"

# Every new session of your user
[Environment]::SetEnvironmentVariable("SFORM_TELEMETRY_OPTOUT", "1", "User")
```

In a pipeline, set the variable in the `env` of the job like the sign-in variables above.

### Settings of the platform

The project that the usage data and the [error reports](#error-reports) go to comes from the platform you use. `sform` asks the API again when the last answer is an hour old, or ten minutes after a request that failed. The request carries no name, session or credential of yours. Only the first run against an API waits for the answer, two seconds at most, and a run without an answer uses the values `sform` was built with. The answer stays in `client-configuration.cache.json`.

Your own values win over the platform's, each on its own. Set them in `app.config.json`, in the folder of the installed tool:

``` json
{
  "logging": { "sentryDsn": "https://<key>@<host>/<project>" },
  "telemetry": { "postHogProjectToken": "phc_…", "postHogHost": "https://eu.i.posthog.com" }
}
```

Or set them as variables, which also survive an update of the tool: `SFORM_logging__sentryDsn`, `SFORM_telemetry__postHogProjectToken` and `SFORM_telemetry__postHogHost`. An empty value turns the error reports or the usage data off. With all three set, or with `DO_NOT_TRACK` or `SFORM_TELEMETRY_OPTOUT`, `sform` does not ask.

### Error reports

`sform` reports these failures to Sentry in the EU cloud, once, when the command has failed: a crash (exit code `1`), a failed sign-in, a refusal or failure of the API that the command does not handle itself, a service it could not reach, and a command line it could not parse. A failure a command handles itself, such as a key it refuses before any call, is not reported. A report says how the tool was used, never what you typed.

| Sent | Example |
|---|---|
| What happened, with the HTTP status of a refused or failed call, the command by its full name, and the names of the options you gave | `Unhandled exception at sform storyteller kv set --secret --projectKey` |
| For a crash, a failed sign-in or a service it could not reach: the type of the failure and of each failure inside it, where in `sform` they happened (the stack), and the first line of each message, at most 300 characters, without values | `System.IO.FileNotFoundException`, `Could not find file '***'.` |
| The version of `sform`, release or development build, the operating system, the .NET version, the time zone, the culture, the memory and thread-pool figures of the process, and the loaded assemblies with their versions | `42.Platform.Cli@0.8.85-alpha+0cab16204f`, `production` |
| The installation id of the usage data, when telemetry is on | `3f1c2a9e5b7d4c119e0a2d4f6b8c1a07` |

Without values means that these become `***` in a message: what you typed on the command line; the names of the organizations, projects and views of your settings, of `STORYTELLER_PROJECT`, `STORYTELLER_VIEW` and `STORYTELLER_KEY`, and of a machine's credential, with its machine id; the values of the address, client and file variables (`STORYTELLER_ENDPOINT`, `STORYTELLER_CLIENT_ID`, `STORYTELLER_TOKEN_URL`, the certificate and token files), of `SFORM_HOME` and of the settings in `SFORM_<section>__<key>`; your user name, the name of the machine and your profile folder; quoted text, file paths, the path and query of addresses, e-mail addresses and ids. An unquoted path with a space in the name of its file may keep the last words of that name. Tokens, keys, passwords and certificates become `[Filtered]`. A message `sform` cannot scrub in time is not sent at all.

Never sent: arguments and option values, the token of an unknown command or option, the rest of a message, the API's answer, your name or e-mail, and the name of the machine. Of a sign-in service's error only the first line goes, scrubbed as above. `sform` keeps nothing for Sentry, in `SFORM_HOME` or anywhere else. `DO_NOT_TRACK` and `SFORM_TELEMETRY_OPTOUT` turn the error reports off with the usage data.

## Settings

`sform` keeps your preferences in `sform.settings.json`, in the same folder as the stored session and `telemetry.json`: `%LOCALAPPDATA%\.42for.net` on Windows and `~/.42for.net` elsewhere, or `SFORM_HOME` when it is set (see [Where sform keeps its files](#where-sform-keeps-its-files)). Tool updates keep it. These preferences are yours alone. The settings of a project, which every member of the project sees, are described in [Project settings](#project-settings).

| Key | Values | When it is not set |
|---|---|---|
| `editor.type` | `vscode`, `neovim`, `vim` or `custom`: the editor of `story config edit`, `config patch`, `template edit`, the schema edit commands and `project settings edit` | `$VISUAL`, then `$EDITOR`, else `sform` asks on the first edit and saves the answer |
| `editor.command` | The command line of a `custom` editor, e.g. `code --wait`; `sform` appends the file path | – |
| `access.project` | `<organization>.<project>`: the default project of the commands without `-p` | `house.main` |
| `access.view` | The default view of the commands without `-v` | `default` |
| `output.icons` | `auto`, `always` or `never`: the icons of the project's types in the console output, see [Project settings](#project-settings) | `auto`; `SFORM_ICONS` wins over the key |
| `output.projectSettings` | `project` or `builtin`: whether the console output shows the project's type names, colors, icons and date format, or the built-in ones, see [Turn them off](#turn-them-off) | `project`; `SFORM_PROJECT_SETTINGS` and `--builtin` win over the key |

`sform account settings` lists every key with the value the commands use and where it comes from: `settings`, a legacy file (see below), `$VISUAL` or `$EDITOR`, `STORYTELLER_PROJECT` or `STORYTELLER_VIEW`, a machine sign-in, which never uses the default project, `SFORM_ICONS` or `SFORM_PROJECT_SETTINGS`, or `default`. When one of the last two variables has a value that the key does not take, the list notes it and shows the value the key has without the variable. None of these commands needs a sign-in.

``` powershell
sform account settings                                           # the keys, their values and sources
sform account settings --path                                    # only the file, e.g. code "$(sform account settings --path)"
sform account settings --json                                    # the values as JSON
sform account settings editor                                    # pick the editor from a list
sform account settings editor vscode                             # or name it: vscode, neovim, vim
sform account settings editor custom --command "code --wait"    # any command; it should wait until you close the file
sform account settings set access.project contoso.payments
sform account settings set access.view preview
sform account settings set output.icons never                    # no icons of the project's types
sform account settings set output.projectSettings builtin        # the built-in type names and dates
sform account settings unset editor.type                         # ask again on the next edit
```

`sform account set` sets the default project too, from the projects of your account, and `sform account register` and `sform account points create` set the project they create. `sform account points delete` clears `access.project` and `access.view` when it deletes the default project or its organization, and `sform story views delete` sets `access.view` back to `default` when it deletes the default view of the default project; each says so. A default that `STORYTELLER_PROJECT`, `STORYTELLER_VIEW` or an `SFORM_access__` variable gives gets a note instead, as `sform` never changes the environment.

A custom command, and `$VISUAL` or `$EDITOR`, is the executable, or a path in quotes, followed by its arguments, e.g. `"C:\Program Files\Notepad++\notepad++.exe" -multiInst -nosession`; no shell expands it. On Windows `sform` finds the executable on the `PATH` with the extensions of `PATHEXT`, so `code --wait` starts `code.cmd`. When the editor of `$VISUAL` or `$EDITOR` cannot be started, `sform` asks for one instead.

Earlier versions kept the editor in `editor.config.json` and the default project in `access.default.json`, next to the `sform` assembly. `sform` still reads them while `sform.settings.json` has no section of its own for them, and moves both into it on the first change. `dotnet tool update` deletes the folder of the old version with the files in it, so after the update that brings `sform.settings.json` you choose the editor and run `sform account set` once more; from then on they survive updates.

A change rewrites the whole file, so comments in it are not kept. When the file is damaged, `sform` says so on standard error and uses no editor and no default project from it until you fix it: `sform account settings --path` shows where it is.
