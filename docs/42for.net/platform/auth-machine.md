# Authentication of machines

A **machine** is anything that uses the platform without a person in front of it: a service that reads its configuration, a pipeline that writes it, a nightly script. It can't type a code or tap a phone, so it needs another way to prove who it is. This page shows the ways there are, which one to pick, and how to stop a machine when you have to.

Machines belong to a **project**. A machine has no role; it has a list of single permissions, its [scopes](#what-a-machine-may-do).

## Pick a credential

| Kind | What the machine holds | How long it lives | Hosted platform | [Your own deployment](self-hosting) |
| --- | --- | --- | --- | --- |
| **Federated** | Nothing of ours. The system it runs on vouches for it | Each 2S token 15 minutes | Yes, once an Administrator enables it | Yes |
| **API key** | A long random key | Until you replace or delete it | Yes, the default | Yes |
| **Certificate** (mTLS) | A certificate with its private key | 365 days, or 1 to 3650 if you choose | Yes, once an Administrator enables it | Yes, after some setup |
| **Certificate and API key** | Both, and both are checked | As above | Yes, once an Administrator enables it | Yes, after some setup |
| **Client credentials** | An id and a secret of your identity provider | The provider decides | No | With WorkOS AuthKit |

**Our advice:** use a **federated** machine wherever your code runs on a system that can vouch for it: GitHub Actions, Kubernetes, Azure, AWS, Google Cloud, Vercel, or another one that issues OpenID Connect tokens. There is no key to store, to leak or to replace. Take an **API key** where that isn't possible, or to try things out.

::: info What you read when you sign up
"No stored passwords, no long-lived keys waiting to leak. A machine proves who it is with its own mTLS certificate or a federated token from the system it runs on, and gets exactly the access its scopes allow." On the hosted platform that is true once you use federated machines or certificates. A new project starts with API keys, which are long-lived. So please enable **Federated** first and turn API keys off when you don't need them.
:::

### The rules of your project

Each project has a **machine authentication policy**: which kinds it accepts, which one is the default, and how long a new certificate lives. An Administrator sets it in the admin UI, in the project's **Settings** under **Machine authentication**, or with `sform`:

```powershell
# show the policy
sform account machine machine-auth

# accept both kinds, API key stays the default
sform account machine machine-auth -k api-key -k federated -d api-key

# accept federated machines only
sform account machine machine-auth -k federated
```

The `sform` commands on this page change the default project of your `sform`. Pick it first, for example with `sform account set -p acme.billing`, or add `-p acme.billing` to a command.

`machine-auth` sets the whole policy, so name every kind you want to keep. Turning a kind off stops all its machines within a minute, and turning it on again brings them back.

## Federated machines

The idea is simple: GitHub already knows which repository a job belongs to, and Kubernetes knows which service account a pod has. Each can write that down in a signed token. You tell 2S once whom to believe and about whom, and then your job can show that token instead of a password.

```mermaid
sequenceDiagram
    participant J as Your job
    participant P as Its system<br/>(GitHub, Kubernetes, …)
    participant T as 2S token endpoint
    participant A as 2S API
    J->>P: Who am I? A token for 2S, please
    P-->>J: Signed token, valid for minutes
    J->>T: The token and the machine's id
    Note over T: Is the issuer trusted?<br/>Does a rule of the machine match?
    T-->>J: 2S token, valid for 15 minutes
    J->>A: Read the configuration
```

Two things have to be in place:

- **A trusted issuer**, per project: "we believe tokens from GitHub Actions, if they come from our organization". An Administrator adds it. Nobody is trusted by default, and a project can have up to 20.
- **A rule**, per machine: "this machine is the job of the repository *billing* that deploys to *production*". Everything in it has to match exactly. Only the end of the subject can be left open, with `:*` or `/*`. A machine can have up to 10.

The exchange follows a public standard ([RFC 8693](https://www.rfc-editor.org/rfc/rfc8693), OAuth 2.0 Token Exchange), at an address of your project:

```text
https://api.2s.42for.net/api/v1/<organization>/<project>/access/token
```

`sform`, the .NET libraries and the C# SDK do the exchange for you and renew the token in time. You need the address only as the **audience**, the part of the token that says whom it is for.

### GitHub Actions

Say your project is `acme/billing` in 2S, and the repository is `acme/billing` on GitHub.

**1. Enable the kind and trust GitHub** (Administrator, once per project). `65` stands for the id of your GitHub organization. Names can be taken over by somebody else, ids can't, so 2S insists on an id. (A backtick continues a line in PowerShell; in Bash, write `\` instead.)

```powershell
sform account machine machine-auth -k api-key -k federated -d api-key
sform account machine issuer set github `
  --issuer https://token.actions.githubusercontent.com `
  --require-claim repository_owner_id=65 `
  --description "GitHub Actions of acme"
```

**2. Create the machine** with its rule. `74` stands for the id of the repository. **Check the subject first:** GitHub puts the ids into it, as below, for repositories created, renamed or transferred after 15 July 2026. For an older one, write `repo:acme/billing:environment:production`.

```powershell
sform account machine create --issuer github `
  --audience https://api.2s.42for.net/api/v1/acme/billing/access/token `
  --subject repo:acme@65/billing@74:environment:production `
  --claim repository_id=74
```

It prints the machine's id and the variables that your job needs. In the admin UI, both are on the **Machines** page: **Add trusted issuer** starts from a template for GitHub Actions, and a new machine has the audience filled in.

**3. Use it in the workflow.** There is no password in it:

```yaml
jobs:
  deploy:
    runs-on: ubuntu-latest
    environment: production
    permissions:
      id-token: write   # the job may ask GitHub for its token
      contents: read
    env:
      STORYTELLER_ENDPOINT: https://api.2s.42for.net/api
      STORYTELLER_PROJECT: acme.billing
      # the machine's id, not a secret
      STORYTELLER_CLIENT_ID: 3f1c2a9e-5b7d-4c11-9e0a-2d4f6b8c1a07
    steps:
      # install sform here, see below
      - run: sform story config sbt.northwind
```

The job reads the configuration now, but every secret in it still shows as a reference. If it needs the values, too, do two things:

- Create the machine with `-r --scope secrets-read` added to the command of step 2. The scopes of a machine can't be changed later, so if you have one already, create a new one and put its id into the workflow.
- Use [`sform story config export`](/cli/sform#export-to-github-actions) in the job. It fills in the secrets and masks them in the log.

If your project keeps its secrets for some kinds of machines, **Federated machines** has to be one of them, see [Secrets for machines](#secrets-for-machines).

::: warning The sform on nuget.org is too old for this
It is from 2024 and knows no machines of this kind. Until we publish a new one, the workflow builds `sform` from our repository first. Copy the first three steps (checkout, .NET and pack) from [Until sform is published](/cli/github-action#until-sform-is-published), and add this one:

```yaml
- run: >
    dotnet tool install 42.Platform.Cli --global
    --version ${{ steps.sform.outputs.version }}
    --add-source "$RUNNER_TEMP/sform"
```

The commands on this page need the same new `sform` on your computer; [Getting the bits](documentation/#getting-the-bits) shows how to build it. You can do their part in the admin UI instead, but the job itself still needs `sform`.
:::

::: tip When the job is refused
Every mistake in the rule gets the same answer, "The subject token is not accepted for this machine", because we don't tell a stranger which part was wrong. Check the subject and the ids first: `gh api repos/acme/billing --jq '.owner.id, .id'` prints both ids.
:::

### Kubernetes

Kubernetes gives a pod a token for its service account. Ask for one that is made for 2S:

```yaml
serviceAccountName: invoicing   # the account that the machine's rule names
containers:
  - name: invoicing
    env:
      - { name: STORYTELLER_ENDPOINT, value: https://api.2s.42for.net/api }
      # the configuration that this service reads
      - { name: STORYTELLER_KEY, value: "@acme.billing.default.exe.northwind.invoicing.production" }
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
            audience: https://api.2s.42for.net/api/v1/acme/billing/access/token
```

The trusted issuer is your cluster. On EKS it has a public address that 2S reads the keys from. On AKS it has one, too, but on older clusters you have to turn it on first (`az aks update --enable-oidc-issuer`). A cluster without such an address works as well: paste its public keys into the issuer. The machine's rule names the service account, `system:serviceaccount:<namespace>:<name>`.

### Other systems

The admin UI has templates for GitHub Actions, Kubernetes, Vercel, Azure managed identities, AWS and Google Cloud, and **Custom** for any other issuer of OpenID Connect tokens. The steps for each are in [Machine access with workload identity federation](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md#machine-access-with-workload-identity-federation) on GitHub.

## API keys

```powershell
sform account machine create -a exe.northwind.invoicing.production   # reads this one execution
```

- **You see the key once**, when it is created. We keep only a fingerprint of it (a SHA-256 hash), so we can check a key but never show it again.
- **It never expires.** Nothing reminds you either, so write down where you use it, and replace it now and then.
- **Replacing it is immediate:** `sform account machine reset <id>` gives you a new key, and the old one is refused from the next request. There is no time in which both work. If your service can't take that gap, create a second machine, switch over, and delete the first.
- **It names its project.** The organization, the project and the machine's id can be read from the key itself.

Put it into the secret store of your system, and give it to your service as `STORYTELLER_API_KEY`.

## Certificates (mTLS)

A new project doesn't accept certificates until an Administrator [enables them](#the-rules-of-your-project). In [your own deployment](self-hosting), they have to be switched on for the whole deployment first.

With **mTLS** both sides of a connection show a certificate: the server to the client, as on every website, and the client to the server. The machine proves that it holds the private key without ever sending it, so nobody can copy it from a request or a log. That is stronger than any key or token that travels with each request.

- **Creation.** The platform makes the certificate together with its private key and gives you both once, as a file with a password.
- **Lifetime.** 365 days by default. The project can set another default, and each machine its own, from 1 to 3650 days. Plan to replace it in time: create a new machine, switch over, and delete the old one. There is also a command that renews a certificate with the old one, but don't use it yet: the API doesn't accept the new certificate today.
- **Shared certificates.** Several machines can use one certificate, for example all services of one server. Then each of them also needs an API key of its own, because the certificate alone doesn't say which machine it is. That is the kind **Certificate and API key**.

## Secrets for machines

A machine reads secrets when it has the scope **`Secrets.Read`**, and changes them when it has **`Secrets.Write`**. Only somebody who may read secrets can create a machine with one of these scopes. In a new project that is all it takes, with an API key as well as with a federated token.

But whoever copies an API key can act as the machine until somebody replaces the key. So an Administrator can keep the secrets of a project for machines that don't rely on such a key. The setting is called **Only these machines get secrets**. It has two boxes, and nothing is ticked at first:

| Ticked | Who gets the secrets | Hosted platform |
| --- | --- | --- |
| Nothing | Every machine with the scope | Yes, the default |
| **Federated machines** | Only machines that sign in with a token of the system they run on | Yes, once your project [accepts them](#the-rules-of-your-project) |
| **Machines with a certificate** | Only machines that show their certificate, with or without an API key | Yes, once your project accepts them |
| Both | These two kinds, and no others | Yes, once your project accepts them |

**We recommend Federated machines**, once everything that reads your secrets is one: a copied API key then reads no secret. Open the project's **Settings**, go to **Secrets**, tick the box under **Only these machines get secrets**, choose **Save secrets policy**, and confirm when it asks. Or run:

```powershell
# only federated machines get secrets
sform story kv policy set --secrets-for federated

# every machine with the scope gets them again
sform story kv policy set --secrets-for any
```

What to know about the setting:

- **It holds for the whole project**, and for changing secrets as well as for reading them. People aren't affected; their role decides.
- **A machine that is left out still gets its configuration**, with the references in place of the secrets. The header `X-2S-Secrets-Withheld` says why: `federation-required` when only **Federated machines** is ticked, otherwise `mtls-required`. But a service with our .NET configuration provider doesn't start with such an answer, and a configuration with a secret inside a longer text, such as a connection string, gives an error. So move your services first, and tick the box afterwards.
- **It never opens by itself.** When your project stops accepting the machines of a ticked box, the secrets stay closed to all the others. An Administrator has to untick the box first.
- **An older project may still have a limit.** Secrets used to go only to machines with a certificate. If your machines get `mtls-required` although nobody chose that, untick **Machines with a certificate**, or use the second command above.

Whatever you tick, a machine with secrets deserves some care:

- use federated machines for everything that reads secrets, and stop accepting API keys in that project if you can;
- give `Secrets.Read` only to machines that need it, each restricted to its own part of the catalog;
- give `Secrets.Write` to as few machines as you can. A machine that changes secrets can't be restricted to a part of the catalog, so it reaches the secrets of the whole project;
- don't give one machine both `Secrets.Read` and `Configuration.Write`. It could put a reference to any secret of the view into its own configuration and read the value there, even when it is restricted;
- keep the secrets of different products in different projects.

## What a machine may do

You choose a machine's **scopes** when you create it. Without a choice, it reads annotations and configuration.

| For | Scopes |
| --- | --- |
| **Everyday work** | `Annotation.Read`, `Annotation.Write`, `Configuration.Read`, `Configuration.Write`, `Secrets.Read`, `Secrets.Write` |
| **Management** | `Configuration.Transfer` (export and import), `Schema.Write`, `Template.Write`, `Annotation.Manage` (delete and restore), `KeyValue.Manage` |

The admin UI offers ready-made sets for the common jobs:

| Preset | For |
| --- | --- |
| **Runtime reader** | A service that reads its configuration |
| **Runtime with secrets** | The same, with its secrets |
| **CI writer** | A pipeline that writes annotations and configuration |
| **Git sync** | A pipeline that keeps a view in a Git repository |
| **Backup** | A nightly export, without the values of secrets. For those, add `Secrets.Read`. Don't restrict this machine to a part of the catalog, or it can't export |
| **Schema deployer** | A pipeline that deploys schemas and templates |

- **Restrict it to its place.** With `-a exe.northwind.invoicing.production` the machine reaches that annotation and everything under it, and nothing beside it. It still receives the values that this annotation inherits, and it gets secrets only as part of its configuration. If it may also write configuration, [the restriction doesn't protect the other secrets](#secrets-for-machines).
- **Nobody gives more than they have.** A Contributor creates machines, a machine for secrets takes the role Contributor with secrets, and one with a management scope takes an Administrator. Creating one also needs a [recent sign-in](security#a-recent-sign-in-for-what-matters-most).
- **A machine never manages access.** It can't create machines, invite people or change a policy.
- **It works in all views of the project.** You can't restrict it to one view yet.
- **Scopes are final.** To change them, create a new machine and delete the old one.

## Use it

- [`sform` in a pipeline](/cli/sform#sign-in-from-a-pipeline): all variables, for every kind of machine and every system.
- [The GitHub Action](/cli/github-action): exports a configuration to a job, with its secrets masked in the log.
- [The configuration provider for .NET](documentation/configuration): the same variables for the address and the sign-in. Instead of `STORYTELLER_PROJECT` it needs `STORYTELLER_KEY`, the full key of the configuration your service reads. The other .NET [libraries](documentation/) read the same variables for the sign-in; the [TypeScript SDK](documentation/typescript-sdk) takes the values in code.

The .NET libraries aren't on nuget.org yet, and the TypeScript SDK on npm is from 2024. Until we publish new ones, you build them from our [repository](https://github.com/akobr/mono.me).

## Stop a machine

Lost a key, or not sure where it went? **Delete the machine.** That is the fastest way for every kind, and it doesn't ask for a recent sign-in.

| What you do | When it takes effect |
| --- | --- |
| Delete a machine | At its next request |
| Reset an API key | The old key is refused at the next request |
| Turn a kind off in the project's policy | Within a minute, for all machines of that kind |
| Change a rule of a federated machine | For new tokens at once. A token it already has works to its end, up to 15 minutes |
| Change or remove a trusted issuer | For new tokens within a minute: a removed issuer gives none, a changed one follows its new rules. A token that a machine already has works to its end, up to 15 minutes. To stop the machine now, delete it |
| Revoke a shared certificate | Within 5 minutes |

Creating, resetting and deleting a machine, and every change of its rules, of a trusted issuer or of the policies, is recorded in the [access audit log](security#audit-logs) with the person who did it.

## Next

- [Security](security) — secrets, roles, sign-in and audit
- [Cloud hosting](cloud) — where everything runs
- [Authentication on GitHub](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md) — every detail, for those who build against the API
