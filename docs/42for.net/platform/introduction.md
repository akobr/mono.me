# Introduction to the 2S Platform

**The 2S Platform keeps the configuration and secrets of all your applications in one catalog that knows your customers, made for small teams that build with AI and for B2B teams whose product is set up a little differently for every customer.**

*Built to tame the configuration mayhem of complex systems and fast-growing application catalogs, AI-made ones included.*

<!--@include: ./parts/early-access.md-->

## The problem it solves

It starts with one `appsettings.json`. Then a customer needs a longer timeout, staging needs its own database, and an agent adds a new service with settings of its own. A year later, the setup of one customer lives in four files, two pipelines and somebody's memory, the secrets sit in variables of a build server, and nobody can say what that customer gets, or why.

2S puts all of it in one place:

- **One catalog of your product.** Customers, applications, environments, and who uses what, described with [annotations](annotations).
- **Every difference stored once.** A value written on a customer reaches every application of that customer, and 2S merges the layers when a service reads its [configuration](configuration). One read tells you where each value comes from.
- **Secrets that stay secret.** Key/value pairs from plain public values to secrets encrypted with a key you hold yourself. A person gets only what their role allows, and a service or pipeline only what its scopes allow.
- **The same answer everywhere.** A .NET service reads it with the configuration provider, a pipeline with `sform` or the GitHub Action, a person in the admin UI, and an AI assistant through the MCP server.

## How you use it

Sign up at [app.2s.42for.net](https://app.2s.42for.net). The onboarding creates your organization and its first project. All customer data, configuration, secrets and machine access are stored and processed only in the EU (Sweden). Three things around them are elsewhere: signing in goes through WorkOS in the USA, which gets names, email addresses and sign-in details; error reports and usage analytics go to Germany; and the files of the admin UI, which hold no customer data, come from a global network. [Cloud hosting](cloud) has the details. The platform is free to use while we shape its pricing. Or run 2S yourself: the source is [on GitHub](https://github.com/akobr/mono.me), and [Self-hosting](self-hosting) says what it takes.

Then pick your tools: the [admin UI](admin-ui) in the browser, [`sform`](/cli/sform) in a terminal or a pipeline, the [libraries for .NET and TypeScript](documentation/) in your services, and the [MCP server](documentation/mcp) for your AI assistant.

## Can you trust it?

A fair question before you hand over your configuration and secrets. Four pages answer it in plain words, limits included:

- [Cloud hosting](cloud) — where your data is, who helps us run the platform, and what happens when something breaks
- [Security](security) — how secrets are protected, who can reach them, and what isn't there yet
- [Authentication of machines](auth-machine) — how a service or a pipeline proves who it is
- [Self-hosting](self-hosting) — your own copy in your own Azure subscription

## See it first

The [live demo](live-demo) is the exhibition: a read-only project of Fourth Wall Software, a fictional software house, and its customers Acme Corp and Globex. Anyone with an account can join it.

## Storyteller, and what may come beside it

Storyteller is the part of 2S that runs today. It holds the catalog and its configuration, and every page of this guide is about it.

The first idea of 2S had two more parts: a **supervisor** that watches the running applications and raises an alarm when something looks wrong, and a **scheduler** that starts jobs at their time or on their event. Both are still ideas. The [overview](overview) describes them, and the [road map](road-map) says what exists, what comes next, and what is only an idea.

::: info Modulith
2S comes from the [modulith](../architecture/modulith) way of building a product: one product, many applications around it. The overview borrows two words from that section: the **ecosystem**, your product with all its applications, and a **satellite**, one application in it.
:::

::: tip
The catalog doubles as documentation of your product. That is handy when new people join your team, and even more so during an incident, when you need to know fast who runs what, where, and with which setup. **Transparency and visibility** are among the most fundamental properties of a healthy product.
:::

## The annotation guide

Storyteller is the actor that holds the catalog. The pages below explain how a product is described with annotations, how configuration stays flexible without a private copy of every deployment, and how that looks on products that are already in production somewhere.

- [Annotations](annotations) — the seven records, what each one is for, and how they are addressed
- [Configuration](configuration) — store the difference once, read the merged setup
- [How to model a product](modeling) — which noun becomes a subject, a context, or a responsibility
- [Using the platform](using-the-platform) — the scopes, the reads a service makes, and the writes that build the catalog
- [Examples](examples/) — a B2B SaaS, a consumer finance suite, a distributed platform, a versioned monolith, a physical product, and a device fleet

## For developers

Want to plug a service in rather than read about it? The [developer guide](documentation/) is the short, friendly tour of every package we ship: the .NET configuration provider, Hosting, Aspire, the SDKs, `sform` and the MCP server. Its [quick start](documentation/quick-start) gets a .NET service reading its configuration in five steps.
