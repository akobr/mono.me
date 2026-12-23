# Security

You are about to trust this platform with the configuration and the secrets of your applications. This page says how they are protected, who can reach them, and, just as openly, [what isn't there yet](#what-isn-t-there-yet). It describes the **hosted platform**; [Cloud hosting](cloud) says where everything runs.

## In short

<div class="tip custom-block" style="padding-top: 8px">

- **Secrets are encrypted once more**, value by value, on top of the encryption of the database. For the strictest level, only you hold the key.
- **2S alone decides who may do what.** Five roles, kept in Sweden, checked on every request. A change counts from the next one.
- **Nobody signs in on your behalf.** Impersonation is blocked, secrets and roles ask for a recent sign-in, and every change of access lands in an audit log.
- **Machines get only what they need:** single scopes, one project, and one part of the catalog if you want.
- **AI assistants never get a secret value,** and most of them can only read.
- **We're in early access.** Nobody independent has tested or certified the platform yet.

</div>

## Secrets

A **secret** is a key/value pair with a protection level. You choose the level per pair, and an Administrator chooses which levels a project allows. A new project starts with **Public** and **Standard**.

| Level | Who holds the key | Who can read the value |
| --- | --- | --- |
| **Public** | Nobody, it isn't a secret | Everybody in the project |
| **Standard** | We do: a key per project in a vault in Sweden | People and machines with the right to read secrets. Our servers decrypt it for them |
| **HSM** | Meant for a key in security hardware. [Don't count on that yet](#what-isn-t-there-yet) | The same as Standard |
| **BYOK**, bring your own key | You do, in your own Azure Key Vault. You let our servers use it, and you can take that back | The same as Standard, for as long as you let us |
| **HYOK**, hold your own key | Only the recipients you choose. We never get their private keys | Only the recipients. **Not even us** |

For Standard, HSM and BYOK, every version of every value is encrypted with a random key of its own (AES-256-GCM), and that key is locked with the project's key in the vault. The project's key never leaves the vault, and it is replaced once a year.

### What "not even us" means

The onboarding says that secrets can be "encrypted for the one recipient that needs them, so that nobody else can read them, not even us". That is **HYOK**, and only HYOK: the value is encrypted on your side, in the browser, in `sform` or in an SDK, before it is sent. We store something we can't open. A project can have up to 20 recipients.

Know its limits before you rely on it:

- **We still see everything around the value:** the name of the pair, who wrote it and when, who its recipients are, and how long the encrypted value is.
- **You get the recipients' public keys from us,** and the admin UI's code too. If you want to rule us out completely, encrypt with `sform` or an SDK that you built yourself, and compare the public keys with your own copy.
- **A lost private key is a lost value.** We can't help.

With the other levels our servers read the value to deliver it. So there you trust us and our access rules, not mathematics.

### Bring your own key

With BYOK you can cut us off: disable the key or take our permission back. This isn't instant. Our servers keep a decrypted value in memory until nobody has read it for 5 minutes, so one that is read all the time can stay longer. Your vault has to be reachable over the public internet. And if you delete the key, the values are gone for good.

### Where a secret isn't protected

Only a value stored as a secret pair is a secret. **A password typed straight into a configuration, a template or an annotation is ordinary text**, and every Reader sees it. Store it as a pair and [bind the configuration to it](configuration).

A configuration that uses a secret still opens for somebody who may not read it. The secret's place shows only the reference, such as `@secret(db.password)`, and never the value.

More about the levels: [Key/values on GitHub](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/key-values.md#protection-levels).

## People and roles

Every project has its own list of members, and every member has one role. Each role includes the ones above it in this table:

| Role | What it adds |
| --- | --- |
| **Reader** | Reads the catalog, configuration, schemas, templates and public values. Sees that a secret exists, not its value |
| **Contributor** | Changes all of that, and creates machines without access to secrets |
| **Contributor with secrets** | Reads and writes the values of secrets, and creates machines that may |
| **Administrator** | Manages members, invitations, policies and trusted issuers, exports and imports whole views, deletes for good, and reads the audit logs |
| **Owner** | Manages other Owners |

- **The organization is separate.** A role in the organization gives no access to its projects, not even to its Owner. One exception: the organization's Administrators and Owners read the access audit log of all its projects.
- **A change counts at once.** The role is read from our database on every request, never from the sign-in, so a person you remove is out with their next click.
- **There is always an Owner.** The last one of a project or organization can't leave or be removed.
- **Invitations are personal.** Only the person with the invited, verified email address can accept one. It is valid for 7 days, or 1 to 30 if you choose. When an Administrator leaves, check the invitations they sent: an open one stays valid until you revoke it.

## Sign-in and identity

### Who verifies who you are

Sign-in to the 2S Platform is provided by **WorkOS, Inc.** (USA), with its product AuthKit. WorkOS verifies who a person is, and a valid WorkOS sign-in lets that person into the 2S Platform. **What a person may do with any data is decided only by the roles that the 2S Platform stores in the European Union.** WorkOS has no part in that decision.

Signing in takes a one-time code sent to your email and a second factor, such as an authenticator app.

### How we limit who can sign in as you

- **No impersonation.** WorkOS's user impersonation feature is turned off. The 2S API also refuses every impersonated session, so it can't be used even if the feature were turned on.
- **A locked-down dashboard.** Only named members can use the WorkOS dashboard, and each of them uses multi-factor authentication.
- **Email changes are logged.** When you open the admin UI, or sign in through the MCP server, with an email other than the one the 2S Platform has stored for you, the 2S API logs it. Changes on administrator and owner accounts are logged separately.

### The risk that remains

WorkOS itself could issue a valid sign-in for any person, for example if its signing keys were compromised or under a legal order. The 2S Platform can't tell such a sign-in from a real one. We accept this risk and tell you about it here, so that you can decide for yourself.

### If you don't accept WorkOS

The hosted platform has one identity provider for everybody, and connecting your own single sign-on would still go through WorkOS. So an identity provider that is only in the EU needs a deployment of its own:

- a **Keycloak** server, which can be hosted in the European Union;
- your own **Microsoft Entra ID** tenant.

You can [host it yourself](self-hosting), or ask us for a dedicated deployment at [hello@42for.software](mailto:hello@42for.software). Either way, the admin UI isn't available in it today, because it signs in only with AuthKit.

### A recent sign-in for what matters most

An open browser tab isn't enough to reach a secret. These need a sign-in of the last **10 minutes**, or the platform asks you to sign in again:

- showing, writing, deleting or exporting secrets;
- giving, changing or removing roles, and inviting people;
- creating a machine or a new key for it, and changing what a federated machine is trusted for.

This is for people. A machine can't sign in again, so for machines the [scopes](auth-machine#what-a-machine-may-do) set the limit. Two settings of an Administrator don't ask for it yet: the policy for secrets and the policy for machines.

## Audit logs

| Log | What it records | Kept for | Who reads it |
| --- | --- | --- | --- |
| **Access** | Roles given, changed and removed, people who joined, machines, trusted issuers and policies. Who did it, when, and the value before and after | 730 days | Administrators and Owners |
| **Secrets** | Showing, exporting, writing and deleting secrets, and changes of their keys. Never a value | 400 days | Administrators and Owners |
| **History** of each annotation | Who changed what, and when | The newest changes, about 140 for each | Every Reader |

- **Access changes can't slip past the log.** The change and its record are saved together, or not at all.
- **Append-only** means that the platform has no way to change or delete a record: no button, no command, no API, not even for an Owner. It isn't a promise against us. Whoever runs the database could technically change it, and a separate, unchangeable archive doesn't exist yet.
- **Not in the logs:** sign-ins, refused attempts and sent invitations. Secrets that a service receives inside its configuration are counted by the hour, not listed one by one.

## Machines

A **machine** is anything that signs in without a person: a service, a pipeline, a script. On the hosted platform it uses one of two things:

- **a federated token**, which is what we recommend. The system it runs on, such as GitHub Actions or Kubernetes, vouches for it, and it exchanges that for a 2S token that lives 15 minutes. There is no password to store or to leak;
- **an API key**, the default of a new project. It is simpler, and it works until you replace or delete it, so treat it as the password it is.

A new project gives secrets to no machine until an Administrator allows it. [Authentication of machines](auth-machine) explains why, and how to set both up.

## AI assistants

An AI app reaches the platform through our [MCP server](documentation/mcp), and only after you signed in and agreed. Then these rules hold, and our API enforces them, not the app:

- **It acts as you, never as more.** It has your role in each project.
- **It never gets the value of a secret,** whatever your role is. It also can't work around that by giving somebody a role that reads secrets, or by creating a machine that does.
- **Most apps only read.** One app may also make changes, within your role: the Claude connector of claude.ai, which we trust for the whole platform. Changes to roles, secrets and machines need your recent sign-in there too.
- **Its changes carry its name.** The logs show you, the MCP server and the app.

What you should know before you connect one:

- **It reads everything else you can read**, including the email addresses of members if you are an Administrator, and that goes to the provider of the AI app.
- **A password stored as plain text is plain text to it, too.** Keep secrets in secret pairs, and don't type them into the chat.
- **You disconnect it in the app itself.** 2S has no switch of its own for that yet. Its access ends within minutes.

## How we run the platform

- **Customers are kept apart.** All organizations share one database, separated by the software and not by separate servers. So we test the separation: before every new version of the API is deployed, automated tests call each of its functions as a person, as an assistant and as a machine of another organization, and expect to be refused. More tests check that no query reaches across organizations.
- **Everything travels encrypted.** All addresses take only HTTPS, with TLS 1.2 or newer. Azure encrypts the stored data as well.
- **No new version without tests and a person.** A new version of the API comes only from the main branch of our [public repository](https://github.com/akobr/mono.me), after its tests passed and a person approved it. It is checked after the deployment, and the previous one goes back if the check fails.
- **The admin UI runs only its own code.** The browser is told to refuse scripts from anywhere else, and to refuse showing the page inside another site.
- **We can reach production, and we say so.** The people who run the platform have access to the database and the vault, to run, support and secure it. Technically this includes everything except HYOK values.

## Security testing

**Security is built into how we develop the platform, and our testing programme grows with it.** This is what it is today, and what it isn't yet:

| | |
| --- | --- |
| **Runs today, automatically** | Tests of the separation between customers, of roles, of the recent sign-in, and of the limits of machines and assistants. They run on every change of the API and before every new version |
| **Done today by hand** | Checks of the sign-in and of the limits of assistants on the running platform, after changes to them |
| **Being added** | Automated scanning of our code and of the packages we use, in the build pipeline, and planned rounds of manual testing of the API, the admin UI, `sform` and the MCP server |
| **Not done yet** | A test by an independent company |

We measure ourselves against two public lists of the [OWASP Foundation](https://owasp.org). The [API Security Top 10](https://owasp.org/API-Security/editions/2023/en/0x11-t10/) names the most common mistakes in APIs, and the tests above cover what it puts first and fifth: reaching somebody else's data, and using a function that your role doesn't allow. The [Application Security Verification Standard](https://owasp.org/www-project-application-security-verification-standard/) is the checklist we use to extend the programme. This is our own yardstick, not a certificate.

## Report a vulnerability

Found something that looks wrong? **Write to [legal@42for.software](mailto:legal@42for.software)** and tell us before you tell others. Please describe what you saw, where, and how we can see it too. Don't open a public issue on GitHub for it, and don't include other people's data.

Want to test the platform on purpose? Ask us at the same address first, and we'll agree on what is in scope. Your own copy, [on your computer](self-hosting#try-it-on-your-computer-first), you can take apart as you like. We don't pay rewards today.

## Compliance

- **GDPR.** For business customers we process personal data under a [Data Processing Agreement](https://42for.software/legal/data-processing-agreement). It names our duties, our [sub-processors](https://42for.software/legal/sub-processors), and how fast we tell you about a breach.
- **ISO 27001.** We are working towards it and set up the platform with it in mind. **We hold no certificate today**, neither this one nor another. The certificates of Microsoft and our other providers cover their part, not ours.

## What isn't there yet

So that you don't find out later:

- **Certificates (mTLS) for machines.** The onboarding names them, and the platform's software has them, but the hosted platform doesn't accept them yet. Use a federated token there.
- **Keys in security hardware.** We don't promise yet that a project's key for the **HSM** level is a hardware key on the hosted platform. Treat the level like Standard.
- **A sign-in on our own address.** Until then, the admin UI keeps your session in the storage of your browser, where a malicious script in the page could read it. We block foreign scripts, and we'll move the session to a protected cookie.
- **A private network.** The API, the database and the vault can be reached from the internet. What protects them is the sign-in and the access rules, not a closed network.
- **An audit archive that nobody can change,** not even us.
- **A scanner in the build pipeline, an independent test and a certificate**, as described above.

The [road map](road-map) says what comes next.
