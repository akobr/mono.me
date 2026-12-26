# Security

You are about to trust this platform with the configuration and the secrets of your applications. This page says how they are protected, who can reach them, and, just as openly, [what isn't there yet](#what-isn-t-there-yet). It describes the **hosted platform**; [Cloud hosting](cloud) says where everything runs.

## In short

<div class="tip custom-block" style="padding-top: 8px">

- **Secrets are encrypted once more**, value by value, on top of the encryption of the database. For the strictest level, only you hold the key.
- **2S alone decides who may do what.** Five roles, kept in Sweden, checked on every request. A change counts from the next one.
- **We make it hard to sign in as you.** Impersonation is blocked, secrets and roles ask for a recent sign-in, and every change of access lands in an audit log. [Some risk remains](#the-risk-that-remains) with WorkOS, the company that signs people in.
- **Machines get only what they need:** single scopes, one project, and one part of the catalog if you want.
- **AI assistants never get the value of a stored secret,** and most of them can only read.
- **We're in early access.** Nobody independent has tested or certified the platform yet.

</div>

## Secrets

You store a value as a **key/value pair**, and each pair has a protection level. On every level except Public, it is a **secret**. You choose the level per pair, and an Administrator chooses which levels a project allows. A new project starts with **Public** and **Standard**.

| Level | Who holds the key | Who can read the value |
| --- | --- | --- |
| **Public** | Nobody, it isn't a secret | Everybody in the project |
| **Standard** | We do: a key per project in a vault in Sweden | People and machines with the right to read secrets. Our servers decrypt it for them |
| **HSM**, hardware security module | Meant for a key in a device that it can't leave. [Don't count on that yet](#what-isn-t-there-yet) | The same as Standard |
| **BYOK**, bring your own key | You do, in your own Azure Key Vault. You let our servers use it, and you can take that back | The same as Standard, for as long as you let us |
| **HYOK**, hold your own key | Only the recipients you choose. We never get their private keys | Only the recipients. **Not even us** |

**Which one to take?** **Standard** fits most passwords and connection strings, as long as you trust us to run the servers that decrypt them. Take **BYOK** if you want to be able to cut us off, and **HYOK** if even we must not be able to read the value.

For Standard, HSM and BYOK, every version of every value is encrypted with a random key of its own (AES-256-GCM), and that key is locked with the project's key in the vault. The project's key never leaves its vault. We replace the keys in our vault once a year. A BYOK key you replace yourself, in your own vault.

### What "not even us" means

The screens you see when you sign up, our onboarding, say that secrets can be "encrypted for the one recipient that needs them, so that nobody else can read them, not even us". That is **HYOK**, and only HYOK: the value is encrypted on your side, in the browser, in `sform` or in an SDK, before it is sent. We store something we can't open. A project can have up to 20 recipients.

Know its limits before you rely on it:

- **We still see everything around the value:** the name of the pair, who wrote it and when, who its recipients are, and how long the encrypted value is.
- **You get the recipients' public keys from us,** and the admin UI's code too. If you want to rule us out completely, encrypt with `sform` or an SDK that you built yourself, and compare the public keys with your own copy.
- **Your application opens the value itself.** It gets the encrypted text and needs the private key and a few lines with the [C# SDK](documentation/csharp-sdk#secrets-the-platform-cannot-read) or the [TypeScript SDK](documentation/typescript-sdk). The .NET configuration provider doesn't do it for you, and the admin UI can't show such a value.
- **A lost private key is a lost value.** We can't help.

With the other levels our servers read the value to deliver it, so you have to trust us.

### Bring your own key

With BYOK you can cut us off: disable the key or take our permission back. Before you set it up, know this:

- **It isn't instant.** Our servers keep a decrypted value in memory until nobody has read it for 5 minutes, so one that is read all the time can stay longer.
- **Your vault has to accept connections from the whole public internet.** A firewall that lets in only certain addresses doesn't work, because our servers have no fixed address yet.
- **To replace the key, create a new version of the same key,** and keep the old version switched on until the platform has moved your secrets to the new one. It notices a new version within about a day. A different key doesn't work: it can't open the secrets you already have.
- **If you delete the key,** the values are gone for good.

### Where a secret isn't protected

Only a value stored as a secret pair is a secret. **A password typed straight into a configuration, a template or an annotation is ordinary text**, and every Reader sees it. Store it as a pair and [bind the configuration to it](configuration).

Somebody who may not read a secret sees only its reference in the configuration, such as `@secret(db.password)`, and never the value. If the secret is just a part of a longer text, such as a connection string, the finished configuration doesn't open for them at all: they get an error instead.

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
- **When somebody leaves, check three more things.** The machines they created keep working, and so does an API key they noted down: the access audit log shows which machines they created or reset, so reset or delete those. An invitation they sent stays open until it ends or you revoke it. And they may remember a secret they have seen, so change the ones that matter.
- **There is always an Owner.** The last one of a project or organization can't leave or be removed.
- **Invitations are personal.** Only the person with the invited, verified email address can accept one. It is valid for 7 days, or 1 to 30 if you choose.

## Sign-in and identity

### Who verifies who you are

Sign-in to the 2S Platform is provided by **WorkOS, Inc.** (USA), with its product AuthKit. WorkOS verifies who a person is, and a valid WorkOS sign-in lets that person into the 2S Platform. **What a person may do with any data is decided only by the roles that the 2S Platform stores in the European Union.** WorkOS has no part in that decision.

Signing in takes a one-time code sent to your email and a second factor, such as an authenticator app.

### How we limit who can sign in as you

- **No impersonation.** WorkOS's user impersonation feature is turned off. The 2S API also refuses every impersonated session, so it can't be used even if the feature were turned on.
- **A locked-down dashboard.** Only named members can use the WorkOS dashboard, and each of them uses multi-factor authentication.
- **Email changes are logged.** When you open the admin UI, or sign in through the MCP server, with an email other than the one the 2S Platform has stored for you, the 2S API logs it. Changes on administrator and owner accounts are logged separately.

### The risk that remains

WorkOS itself could issue a valid sign-in for any person, for example if its signing keys were compromised or under a legal order. The 2S Platform can't tell such a sign-in from a real one.

There is also a way through us. Somebody who gets into our WorkOS dashboard, or gets hold of its key, could change your email address, remove your second factor, and then sign in as you. That's why only a few named people have this access, and why we log a changed email address. This lowers the risk, but it doesn't remove it.

We accept these risks and tell you about them here, so that you can decide for yourself.

### If you don't accept WorkOS

The hosted platform has one identity provider for everybody. The onboarding suggests to "bring your own SSO provider". You can't connect one to the hosted platform today, and even then the sign-in would still go through WorkOS. So another identity provider needs a deployment of its own:

- a **Keycloak** server, which you can host in the European Union;
- your own **Microsoft Entra ID** tenant. Microsoft is a US company too, but the tenant and its administrators are yours.

You can [host it yourself](self-hosting), or ask us for a dedicated deployment at [hello@42for.software](mailto:hello@42for.software). Either way, the admin UI isn't available in it today, because it signs in only with AuthKit. With Keycloak, people can't use `sform` either; they work through the API or an AI assistant.

### A recent sign-in for what matters most

An open browser tab isn't enough to reach a secret. These need a sign-in of the last **10 minutes**, or the platform asks you to sign in again:

- showing, writing, deleting or exporting secrets;
- giving, changing or removing roles, and inviting people;
- creating a machine or a new key for it, and changing what a federated machine is trusted for.

This is for people. A machine can't sign in again, so for machines the [scopes](auth-machine#what-a-machine-may-do) set the limit. Not everything an Administrator does asks for it yet. For example, these don't: the policy for secrets, the policy for machines, adding a new trusted issuer, and exporting a whole view.

## Audit logs

| Log | What it records | Kept for | Who reads it |
| --- | --- | --- | --- |
| **Access** | Roles given, changed and removed, people who joined, machines, trusted issuers and policies. Who did it, when, and what the role or setting was before and after | 730 days | Administrators and Owners |
| **Secrets** | Showing, exporting, writing and deleting secrets, and changes of their keys. Never a value | 400 days | Administrators and Owners |
| **History** of each annotation | Who changed what, and when | The newest changes, about 140 for each | Every Reader |

- **Access changes can't slip past the log.** The change and its record are saved together, or not at all.
- **Nobody can edit the access and secrets logs through the platform.** They are append-only: there is no button, no command and no API that changes or deletes a record before its time is up, not even for an Owner. We ourselves could, because we run the database, and a separate archive that nobody can change doesn't exist yet.
- **The history of an annotation is different.** It keeps only the newest changes, and it goes away with the annotation, 90 days after somebody deleted it or when an Administrator deletes it for good.
- **Not in the logs:** sign-ins, refused attempts and sent invitations. The onboarding says that 2S records every authorization decision. What you find here is every change of who may do what, not every single request that was allowed or refused.
- **Counted, not listed:** secrets that a service or a person receives inside a finished configuration. The log has their number per hour, not each one.

## Machines

A **machine** is anything that signs in without a person: a service, a pipeline, a script. On the hosted platform it uses one of two things:

- **a federated token**, which is what we recommend. The system it runs on, such as GitHub Actions or Kubernetes, vouches for it, and it exchanges that for a 2S token that lives 15 minutes. There is no password to store or to leak;
- **an API key**, the default of a new project. It is simpler, and it works until you replace or delete it, so treat it as the password it is.

A machine gets secrets only when it was created with the scope for them, and only somebody who may read secrets can do that. In a new project this holds for both kinds of machines. An Administrator can [keep the secrets for federated machines](auth-machine#secrets-for-machines), so that a copied API key reads none. [Authentication of machines](auth-machine) says how to set both up.

## AI assistants

An AI app reaches the platform through our [MCP server](documentation/mcp), and only after you signed in and agreed. Then these rules hold, and our API enforces them, not the app:

- **It acts as you, never as more.** It has your role in each project.
- **It never gets the value of a stored secret,** whatever your role is. It also can't work around that by giving somebody a role that reads secrets, by creating a machine that does, or by opening a project's secrets to more kinds of machines.
- **Most apps only read.** One app may also make changes, within your role: the Claude connector of claude.ai, which we trust for the whole platform. Changes to roles, secrets and machines need your recent sign-in there too.
- **Its changes are marked.** With every change, the platform stores you, the MCP server and the id of the app. The id isn't always a readable name.

What you should know before you connect one:

- **It reads almost everything else you can read**, and that goes to the provider of the AI app. This includes the names of the people who changed something, or their email address if they gave no name. The lists of members and invitations aren't available to it.
- **The key of a new machine lands in the chat.** If the assistant creates a machine with an API key, or replaces the key of one, the new key is shown in the conversation, and the provider of the AI app gets it, too. So do that yourself, in the admin UI or with `sform`.
- **A password stored as plain text is plain text to it, too.** Keep secrets in secret pairs, and don't type them into the chat.
- **You disconnect it in the app itself.** 2S has no switch of its own for that yet. Its access ends within minutes.

## How we run the platform

- **Customers are kept apart.** All organizations share one database, separated by the software and not by separate servers. So we test the separation: before every new version of the API is deployed, automated tests call the functions that open an organization's catalog, configuration, secrets, machines and logs, as a person, as an assistant and as a machine of another organization, and expect to be refused. Members, roles and invitations have tests of their own. When we prepare a change of the API, more tests check that a query for the catalog, the configuration or the secrets of one organization never returns another's.
- **Everything travels encrypted.** All addresses take only HTTPS, with TLS 1.2 or newer. Azure encrypts the stored data as well.
- **No new version without tests.** A new version of the API comes only from the main branch of our [public repository](https://github.com/akobr/mono.me), after its tests passed and one of us released it by hand. [Cloud hosting](cloud#how-a-new-version-gets-there) says how we check it afterwards.
- **The admin UI runs only its own code.** The browser is told to refuse scripts from anywhere else, and to refuse showing the page inside another site.
- **We can reach production.** The people who run the platform have access to the database and the vault, to run, support and secure it. Technically this includes everything except HYOK values.

## Security testing

**Security is built into how we develop the platform, and our testing programme grows with it.** This is what we test today, and what is still missing:

| | |
| --- | --- |
| **Runs today, automatically** | Tests of the separation between customers, of roles, of the recent sign-in, and of the limits of machines and assistants. They run on every change of the API and before every new version |
| **Done today by hand** | Checks of the sign-in and of the limits of assistants on the running platform, after changes to them |
| **Planned, not started** | Automated scanning of our code and of the packages we use, in the build pipeline, and rounds of manual testing of the API, the admin UI, `sform` and the MCP server |
| **Not done yet** | A test by an independent company |

The onboarding goes further. It says that we are rolling out the scanning, test the API, the admin UI, `sform` and the MCP server by hand, and resolve every finding within defined timelines. This table is what holds today, and we have no published timelines yet.

Two public lists of the [OWASP Foundation](https://owasp.org) guide us:

- The [API Security Top 10](https://owasp.org/API-Security/editions/2023/en/0x11-t10/) names the ten biggest security risks of APIs. Our automatic tests cover two of them today: reaching somebody else's data, and using a function that your role doesn't allow.
- The [Application Security Verification Standard](https://owasp.org/www-project-application-security-verification-standard/) is the checklist we plan to use as the testing grows. We haven't gone through it yet.

## Report a vulnerability

Found something that looks wrong? **Write to [legal@42for.software](mailto:legal@42for.software)** and tell us before you tell others. Please describe what you saw, where, and how we can see it too. Don't open a public issue on GitHub for it, and don't include other people's data.

Want to test the platform on purpose? Ask us at the same address first, and we'll agree on what is in scope. Your own copy, [on your computer](self-hosting#try-it-on-your-computer-first), you can take apart as you like. We don't pay rewards today.

## Compliance

- **GDPR.** For business customers there is a [Data Processing Agreement](https://42for.software/legal/data-processing-agreement). **It is still a draft and not in force**, until a lawyer has checked it. It names our duties and our [sub-processors](https://42for.software/legal/sub-processors), and says that we tell you about a data breach within 48 hours. The draft is ahead of us in some places. For example, it says that machines use no long-lived keys, and that we already test all our tools by hand. What holds today is on this page.
- **ISO 27001.** We are working towards it and set up the platform with it in mind. **We hold no certificate today**, neither this one nor another. The certificates of Microsoft and our other providers cover their part, not ours.

## What isn't there yet

So that you don't find out later:

- **Certificates (mTLS) for machines.** The onboarding names them, and the platform's software has them, but the hosted platform doesn't accept them yet. Use a federated token there.
- **Keys in security hardware.** We don't promise yet that a project's key for the **HSM** level is a hardware key on the hosted platform. Treat the level like Standard.
- **A sign-in on our own address.** Until then, the admin UI keeps your session in the storage of your browser, where a malicious script in the page could read it. We block foreign scripts, and we'll move the session to a protected cookie.
- **A private network.** The API, the database and the vault can be reached from the internet. What protects them is the sign-in and the access rules, not a closed network.
- **An audit archive that nobody can change,** not even us.
- **Final agreements.** The license agreement, the Data Processing Agreement and the list of sub-processors are still drafts.
- **A scanner in the build pipeline, an independent test and a certificate**, as described above.

The [road map](road-map) says what comes next.
