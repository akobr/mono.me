# Road map of 2S platform

What the 2S Platform can do today, what comes next, and what is only an idea so far. The platform is in early access: it runs, it is free to use while we shape its pricing, and it has no SLA yet.

## What exists

**The catalog**

- Seven kinds of [annotations](annotations): subjects, contexts, responsibilities, units, usages, executions and units of execution, with labels, values, documentation links, validity windows and time zones.
- The history of every annotation, soft delete, restore and purge.
- Views: separate versions of a project's catalog and configuration, such as production and a test environment, and comparing them.
- Project settings: your own names, colors and icons for the annotation types, a default time zone and a date format.
- Export and import of a view as a zip, also as a git repository with every version as a commit.

**Configuration**

- [Configuration](configuration) inherited along the annotations and merged when it is read, with the composition that shows where every value comes from.
- Templates per annotation type, also gated with JSON-e; JSON schemas that refuse a write that does not comply, unless it is forced; bindings to annotation values, key/value pairs and secrets.
- Versions, differences and restore of configurations, templates and schemas.
- Formats for every consumer: JSON, flat, properties, env and YAML.

**Key/value pairs and secrets**

- Pairs on five protection levels: public, and secrets wrapped by a software key in a vault, by a key in a hardware module or by your own key, or encrypted on your side with a key you hold yourself. On the hosted platform, [don't count on the hardware key yet](security#what-isn-t-there-yet).
- A policy per project, rotation, an [audit trail of secrets](security#audit-logs), and usage meters.

**Access**

- Organizations, projects, roles from Reader to Owner, and invitations.
- Machines with API keys, client credentials, certificates (mTLS) and federated tokens from GitHub Actions, Kubernetes, Vercel, Azure, AWS and Google Cloud; each with its own scopes. On the hosted platform, machines use API keys and federated tokens so far.
- A recent sign-in for secrets and access changes, and an append-only audit log of every change of access.
- Sign-in through WorkOS AuthKit, as on the hosted platform. A deployment of your own may use Microsoft Entra ID or Keycloak instead, one provider per deployment: the API and the MCP server accept all three, `sform` signs in with AuthKit or Entra ID, and the admin UI with AuthKit.

**Tools**

- The [admin UI](admin-ui), with the onboarding, the graph of the catalog, modeling, and the exhibition.
- [`sform`](/cli/sform), the command line, and the [GitHub Action](/cli/github-action).
- The [MCP server](documentation/mcp) for AI assistants. On the hosted platform, no AI app gets the value of a secret, and only the Claude connector of claude.ai may write; every other app reads only.

**For developers**

- The .NET [configuration provider](documentation/configuration) with Key Vault references, [Hosting](documentation/hosting), the [Aspire](documentation/aspire) integration and the [configuration formats](documentation/formats).
- The [C# SDK](documentation/csharp-sdk) with client-side encryption, and the [TypeScript SDK](documentation/typescript-sdk).
- A conformance suite that keeps the libraries in step, whatever the language.

**Hosting**

- The hosted platform at [app.2s.42for.net](https://app.2s.42for.net), in the EU (Sweden), with pages on its [hosting](cloud), its [security](security) and the [authentication of machines](auth-machine).
- The [live demo](live-demo): the exhibition, a read-only project that anyone with an account can join.
- The source [on GitHub](https://github.com/akobr/mono.me), including the templates of the Azure deployment, for [hosting it yourself](self-hosting).

## What is next

- **Current packages on nuget.org and npm.** The first prerelease of the .NET libraries, and new prereleases of `sform` and the TypeScript SDK, whose versions there date from 2024.
- **The final agreements of the hosted platform.** The license agreement, the data processing agreement and the list of sub-processors [are online](https://42for.software/legal/) as drafts, until a lawyer has checked them.
- **More security testing.** Automated scanning in the build pipeline, and planned rounds of manual testing. [Security](security#security-testing) says what runs today.
- **Plans and limits per organization.** Measured first, applied later, and announced well in advance. Pricing will be based on usage, not on seats, with a generous free tier.
- **A fair share for every organization.** Limits that keep one busy organization from slowing down the others. The [load test](scalability) of December 2026 measured what the platform takes.
- **Secrets for machines on the hosted platform.** Today an Administrator has to change a project's policy before its machines get secrets; a new project will get there without the detour.
- **AI apps that you allow to write.** Today we decide which apps may write, for the whole platform. A person will be able to allow an app for a project.
- **`sform` without .NET.** Standalone builds for Windows, Linux and macOS, an npm package, and `sform run`, which starts your app with its configuration in the environment, without writing it to disk.
- **A configuration loader for Node.js** that refreshes while the app runs.
- **A playground for the exhibition.** The apps of Fourth Wall Software, running and reading their configuration from the exhibition, with scenarios that change a value and show what happens.

## Only an idea

- **Supervisor:** a watcher of the running applications, with their health, a stream of events, notifications by rules, and AI that spots anomalies.
- **Scheduler:** starts the units of the catalog at their time or on their event. The units themselves exist already.
- **Change events, webhooks and pushed refresh,** so an application learns about a change without asking.
- **Approvals** before a change reaches a protected view.
- **More places for values:** Azure App Configuration, HashiCorp Vault, Doppler or Infisical as stores, and secret references resolved in AWS and Google Cloud.
- **OpenTelemetry tags** from the catalog, and bridges to feature flag libraries such as Microsoft.FeatureManagement and OpenFeature.
- **Configuration loaders for more languages:** Python, Rust, Go and Java.
- **Prices and payment,** once the plans exist.
