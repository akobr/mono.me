# Cloud hosting

This page describes the **hosted 2S Platform**, the one you sign in to at [app.2s.42for.net](https://app.2s.42for.net). It is run by **42for Software AB**, a company in Sweden; that is who "we" means on these pages. You'll read where your data is, who helps us run the platform, what happens when something breaks, and what we can't promise yet. If you'd rather run it yourself, see [Self-hosting](self-hosting).

<div class="tip custom-block" style="padding-top: 8px">

- **Your data is in the EU.** The catalog, configuration, secrets and machine access are stored and processed in one place: Microsoft Azure in **Sweden**.
- **One part of the sign-in isn't.** WorkOS, which verifies who a person is, works in the USA. It gets names, email addresses and sign-in details, never your configuration or secrets.
- **No AI model runs on your data.** An AI assistant can read it only when you, or another member of your project, connects one.
- **It is early access.** One region, a backup of 7 days, and no SLA. Keep your own exports of what matters.

</div>

## Where your data is

| Data | Where |
| --- | --- |
| Your catalog, configuration, schemas, templates and key/value pairs, with their history | Azure Cosmos DB, Sweden Central |
| The keys that protect your secrets | Azure Key Vault, Sweden Central, or your own vault when you [bring your own key](security#secrets) |
| Organizations, members, roles, machines and the audit logs | Azure Cosmos DB, Sweden Central |
| Archives of exports and imports, for 24 hours | Azure Storage, Sweden Central |
| The API and the MCP server, which process all of the above | Azure Functions and Azure Container Apps, Sweden Central |
| Technical logs: which requests came in, with the names in their addresses, and what went wrong | Azure Monitor, Sweden Central, for up to 90 days |
| Error reports and usage analytics | Sentry and PostHog, in their EU clouds in Germany |
| Your name, email address, second factor and sign-ins | WorkOS, USA |

All organizations share one database. Each one has a partition of its own in it, and [Security](security#how-we-run-the-platform) describes how we keep them apart.

### What "only in the EU" covers

When you sign up, a few short screens introduce the platform; we call them the onboarding. One of them says that **all customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden)**. That sentence is about what you put into the platform: annotations, configuration, key/value pairs, secrets, and the machines and roles that may reach them. Three things around it are somewhere else, and you should know them:

- **Signing in** goes through [WorkOS in the USA](#what-workos-receives).
- **Error reports and usage analytics** go to Germany. They are built to leave your data out, but [names can be in them](#what-error-reports-and-analytics-hold).
- **The files of the admin UI** come from a global network. They are the application, not your data.

### The files of the admin UI

The admin UI is a web page: a set of static files that your browser downloads and runs. Azure serves these files from servers around the world, whichever is near you, and the resource that manages them is registered in the USA (Azure's region East US 2), because the service isn't offered in Sweden, and its only region in the EU takes no new customers. The files are the same for everybody and hold no customer data. Your data travels directly between your browser and the API in Sweden.

### AI

The onboarding also says that **the same applies to all AI data processing within the platform**. Today there is none: no part of the hosted platform sends your data to an AI model. If a feature ever does, the processing stays in the EU, its provider becomes a sub-processor that we announce 30 days ahead, and your data doesn't train a model. Section 11 of our draft [Data Processing Agreement](https://42for.software/legal/data-processing-agreement) says so.

**Your own assistant is a different matter.** When you connect Claude or another AI app through our [MCP server](documentation/mcp), what the assistant reads leaves the platform and goes to the provider of that app, under your agreement with them, wherever they run it. Every member of a project can connect one with their own account, and an Administrator can't switch that off yet. The assistant never gets the value of a stored secret. [Security](security#ai-assistants) has the details, and one exception for new machines.

## Who helps us run it

A **sub-processor** is a company that processes data for us. There are four:

| Company | What it does | Where |
| --- | --- | --- |
| Microsoft Azure | Hosts the platform: the API, the database, the vault, the storage and the logs | EU (Sweden) |
| WorkOS | Signs people in, and sends invitation emails | USA |
| Sentry | Collects error reports | EU (Germany) |
| PostHog | Collects usage analytics | EU (Germany) |

The place is where the data is kept. Microsoft, Sentry and PostHog belong to companies in the USA, too, and our agreements with them cover any access from there. The full list, with the companies' legal names, their data and the safeguards for the USA, is at [42for.software/legal/sub-processors](https://42for.software/legal/sub-processors).

### What WorkOS receives

- **When you sign in:** your name, email address and second factor, and the details of the sign-in, such as the IP address, the browser and the time.
- **When you invite somebody:** their email address, how long the invitation is valid, and your user id at WorkOS. Not the organization, the project or the role you invite them to.

The onboarding has a shorter list: it leaves out the second factor and the details of an invitation.

WorkOS never receives your catalog, configuration or secrets, and it doesn't decide what anybody may do. That is decided by the roles that 2S keeps in Sweden. [Security](security#sign-in-and-identity) says what is left of the risk, and what to do if you can't accept a provider in the USA.

### What error reports and analytics hold

- **Error reports** come from the API, the admin UI and `sform`: what failed and where in our code. The API and `sform` remove known patterns of tokens, passwords and email addresses before a report leaves. The admin UI reports a failed call to the API only by its status and error code, but it sends the message of any other error as it is.
- **Usage analytics** come from the admin UI and `sform`: which pages you open, which links and buttons you click, with their text, and which commands run. Clicks in the dialogs and screens that show secrets, documents or people are left out, and no session is recorded.
- **They don't get your name.** The admin UI sends a user id without a name or email, `sform` a random id of the installation. But your browser and `sform` talk to Sentry and PostHog directly, so both can see your IP address, and they get details such as your browser or operating system.

::: warning Keep secrets and personal data out of names
The **names** of organizations, projects, views, annotations and keys can end up in error reports, analytics and our logs. Values don't belong there and we build the reports to leave them out, but a name such as `password-is-hunter2` can't be recognized.
:::

To turn them off:

- **`sform`:** set `DO_NOT_TRACK=1`, which stops both ([Telemetry](/cli/sform#telemetry)).
- **The admin UI:** the Do Not Track or Global Privacy Control setting of your browser stops the analytics. Error reports have no switch.

## Availability, backups and recovery

The hosted platform is in early access. This is what you get today.

### Availability

- **No SLA.** We promise no availability, response times or support hours yet, and there is no public status page. Need help? Write to [legal@42for.software](mailto:legal@42for.software), and we answer as soon as we can.
- **One region, no standby.** Everything runs in Sweden Central. If the whole region fails, the platform is down until Azure brings it back.
- **It sleeps when nobody uses it.** The first request after some idle minutes takes about 5 seconds. The next ones are fast; [Scalability](scalability) has the measured numbers.
- **The capacity is shared.** No organization has a share of its own reserved yet, so a very busy one can slow the others down.

Your services don't have to stop when we do. The [.NET configuration provider](documentation/configuration) keeps the last good configuration in memory, and with a cache directory your service even starts without us. If the service receives secrets, that works only once you also set up the encryption of that cache; its page shows how.

### Backups and recovery

- **The database is backed up continuously**, and we can restore it to any moment of the last **7 days**. The backup is in Sweden too, so it helps against a mistake, not against losing the region.
- **It is made for us, not for one customer.** A restore brings back the whole database, so we can't simply turn back one project for you. We also don't promise a recovery time.
- **Keys can't be lost by accident.** A deleted key of the vault stays recoverable for 90 days, and nobody can shorten that.

### What you can undo yourself

| What | How long |
| --- | --- |
| A deleted annotation, [restored](admin-ui#deleting-and-restoring) with its configuration | 90 days |
| A deleted key/value pair | 90 days |
| A deleted view, project or organization, [restored](admin-ui#deleting-projects-organizations-and-views) with everything in it | 14 days |
| An older version of a configuration, schema or template | 365 days after it was replaced |
| An older version of a key/value pair, which you read and save again | 365 days after it was **written** |

Mind the last line: if you replace a password that is more than a year old, the old one is gone at once.

### Your own copy

An Administrator or Owner can [export](admin-ui#export-and-import) at any time, in the admin UI or with `sform`:

- **a view**, as a zip archive with its annotations, configuration, schemas and templates. A view is one edition of a project's catalog. A project starts with one, `default`, and it holds all your environments; if you made more, export each one. The archive never contains the value of a stored secret. But a password typed straight into a configuration is in it, also one you took out later, because the archive holds the older versions, too;
- **its key/value pairs**, on their own. The values of secrets are included only when you ask for them and your role may read them.

Members, roles, machines, project settings, policies and audit logs are in neither, so keep a note of them. Deleted annotations, deleted key/value pairs and older versions of pairs aren't in them either.

Please export everything you can't afford to lose, for example in a nightly pipeline. A pipeline gets the values of secrets only when its machine [may read them](auth-machine#secrets-for-machines).

### How a new version gets there

- **The code is public**, and a new version of the API is deployed only from the main branch, after its automated tests passed and one of us released it by hand. That can be the person who wrote the change; we have no rule for a second reviewer yet.
- **Each deployment of the API is checked.** It has to answer, report the right version and let a test machine read a secret. If it doesn't, the previous version goes back automatically, as long as we still have its package. We keep packages for 30 days; without one, we put the version back by hand.
- **You can look which version runs:** [api.2s.42for.net/api/v1/health/build](https://api.2s.42for.net/api/v1/health/build) answers with the commit on GitHub.

## When you leave

Export what you need first. An Owner can [delete a project or a whole organization](admin-ui#deleting-projects-organizations-and-views), in the admin UI or with `sform`: it is gone for everyone at once, stays restorable for 14 days, and is then removed for good. You can't delete your account yourself yet: tell us at [legal@42for.software](mailto:legal@42for.software), and we do it for you.

When your agreement with us ends, section 11 of our draft [Customer License Agreement](https://42for.software/legal/customer-license-agreement) sets the time: your access stops, but for 30 days you can ask us to open it again for an export. We delete your data by day 60, and the last copies in backups and logs are gone by day 90. We aren't quite there yet with the technical logs: a line in them stays for up to 90 days after it was written, so a name in one can last a little longer.

While you use the platform, you delete annotations, configuration, key/value pairs, views, machines and members yourself. Some traces stay for a while: older versions of a deleted configuration for up to 365 days, and the audit logs for up to two years. Ask us if something must go sooner.

## The exhibition

The [live demo](live-demo) is a project on the same hosted platform that anyone with an account can join. If you do:

- **you become a Reader of that one project**, which changes nothing in your own organization;
- **other visitors don't see you**, and you don't see them. The list of members is only for the project's Owner, which is us;
- **we see your name and your user name**, which is usually your email address;
- **you can leave at any time**, with **Leave project** on the project's **Settings**.

## The agreements

When you create an organization or join the exhibition, you accept the [Customer License Agreement](https://42for.software/legal/customer-license-agreement) and, as a business, the [Data Processing Agreement](https://42for.software/legal/data-processing-agreement). If somebody invited you, the admin UI asks you when you open it. How we handle your own account data is in the [Privacy Policy](https://42for.software/legal/privacy-policy).

**Today all of them are still drafts**, version 0.1. Where a draft and these pages differ, these pages describe what the platform does today. For example, a draft says that machines use no long-lived keys, but a new project starts with API keys. Once an agreement is final, it counts. Found a difference? Tell us: [legal@42for.software](mailto:legal@42for.software).

## Next

- [Security](security) — secrets, roles, sign-in, audit, and what isn't there yet
- [Authentication of machines](auth-machine) — how a service or a pipeline proves who it is
- [Self-hosting](self-hosting) — the same platform in your own Azure subscription
