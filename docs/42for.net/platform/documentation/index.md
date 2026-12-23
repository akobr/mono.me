---
pageClass: dev-guide
---

# Developer guide <Badge type="warning" text="preview" />

> One catalog of your product. Every customer, every environment, every odd little difference, written down **once**. Your code asks for its configuration and gets the merge. That's it. That's the trick.

This guide is the friendly, short version of the 2S Platform for people who write code. Each page takes one package, tells you why you'd want it, and gets you to working code in a couple of minutes. The deep, every-edge-case reference lives on GitHub, and every page links to it at the end.

::: tip In a hurry?
Jump to the [quick start](quick-start): from zero to `IOptionsMonitor<T>` in five steps.
:::

## 2S in one minute

You know this folder:

```text
appsettings.json
appsettings.Production.json
appsettings.Production.Northwind.json
appsettings.Production.Northwind.FINAL.json
appsettings.Production.Northwind.FINAL-v2-really.json
```

Every customer and every environment gets a copy, the copies drift apart, and nobody remembers why Northwind has `retries: 7`.

The 2S Platform's **Storyteller** keeps a catalog of your product instead: your customers, your modules, and where each module runs for each customer. Every record in that catalog can hold a small configuration document with **only its own difference**. When a service asks for its configuration, Storyteller merges everything from the general to the specific, and hands back one document.

```mermaid
flowchart LR
  rst["invoicing<br/>currency: EUR, retries: 3"] --> exe
  sbt["northwind<br/>currency: NOK"] --> exe
  cnt["northwind / production<br/>db: prod-sql"] --> exe
  exe(["the service gets<br/>currency: NOK, retries: 3, db: prod-sql"])
```

Write the product default once, the customer's change once, the environment's change once. Done. No copies, and the reason for `retries: 7` has a name, an author and a history.

## Seven words to learn

That's the whole vocabulary. Three are nouns you pick, the rest are the relations between them.

| Word | Code | Think of it as | Example |
| --- | --- | --- | --- |
| **Subject** | `sbt` | Who it is for: a customer, a market, a product model | `northwind` |
| **Responsibility** | `rst` | What you ship: a module, a service, a capability | `invoicing` |
| **Context** | `cnt` | One of the subject's worlds: an environment, a region | `production` |
| **Usage** | `usg` | "This subject uses this responsibility", with its plan and seats | `northwind` uses `invoicing` |
| **Execution** | `exe` | That usage, running in one context: **the thing your service is** | `invoicing` for `northwind` in `production` |
| **Unit** | `unt` | A job or event inside a responsibility | `nightly-export` |
| **Unit of execution** | `uxe` | That job, inside one execution | `nightly-export` of Northwind's production |

The [annotations page](../annotations) tells the longer story, with pictures.

## Read a key like a sentence

Every record has a key, and the key reads left to right, from who owns it to what it is:

```text
@house.main.default.exe.northwind.invoicing.production
 │     │    │       │   │         │         └─ context
 │     │    │       │   │         └─ responsibility
 │     │    │       │   └─ subject
 │     │    │       └─ type code: an execution
 │     │    └─ view: an edition of the catalog (default is production)
 │     └─ project
 └─ organization
```

The part after the view, `exe.northwind.invoicing.production`, is the **annotation key**. With the `@organization.project.view.` in front, it is the **full key**: the one value a service needs to know who it is.

## Which package do I need?

**Writing .NET?**

```mermaid
flowchart LR
  a["A service for one customer"] --> A["Configuration"]
  s["…that needs Key Vault secrets"] --> S["Configuration.KeyVault"]
  b["A worker that serves every customer"] --> B["Hosting"]
  c["An Aspire AppHost"] --> C["Aspire.Hosting"]
  d["A tool or script that talks to the API"] --> D["C# SDK"]
```

**Something else?**

```mermaid
flowchart LR
  e["A tool or web app that talks to the API"] --> E["TypeScript SDK"]
  h["An app in Node, Python or anything else"] --> H["sform run"]
  f["A CI pipeline"] --> F["sform + GitHub Action"]
  g["A chat with your AI assistant"] --> G["MCP server"]
```

## The package map

Everything we serve, at a glance. You usually install **one** of the first four and the rest arrives with it.

| Package | From | In one line | Read |
| --- | --- | --- | --- |
| `42.Platform.Storyteller.`<br>`Configuration` | NuGet | Your configuration in `IConfiguration`, kept fresh, survives outages | [Configuration provider](configuration) |
| `42.Platform.Storyteller.`<br>`Configuration.KeyVault` | NuGet | Secrets resolved by your app, with your app's own identity | [Key Vault secrets](key-vault) |
| `42.Platform.Storyteller.`<br>`Hosting` | NuGet | "Who am I?", the catalog, and a worker for every customer | [Hosting](hosting) |
| `42.Platform.Storyteller.`<br>`Aspire.Hosting` | NuGet | An Aspire AppHost hands the right variables to every project | [Aspire](aspire) |
| `42.Platform.Storyteller.`<br>`ConfigurationFormats` | NuGet, comes with the provider | One document as flat JSON, `.properties`, `.env` or YAML | [Configuration formats](formats) |
| `42.Platform.Storyteller.`<br>`Sdk.NSwag` | NuGet, comes with the provider | The whole API as typed C# clients, with machine sign-in | [C# SDK](csharp-sdk) |
| `42.Platform.Storyteller.`<br>`Abstractions.Annotations` | NuGet, comes along | Keys and models: `AnnotationKey`, `FullKey`, `AnnotationType` | [C# SDK](csharp-sdk#the-packages-that-come-along) |
| `42.Platform.Storyteller.`<br>`KeyValues.ClientEncryption` | NuGet, comes along | Encrypt a secret on your side, so not even the platform can read it | [C# SDK](csharp-sdk#secrets-the-platform-cannot-read) |
| `@42for.net/2splatform.sdk` | npm | The whole API for TypeScript, with Vue Query, Zod and MSW mocks | [TypeScript SDK](typescript-sdk) |
| `42.Platform.Cli` (`sform`) | NuGet, a dotnet tool; soon also [without .NET](/cli/sform#install) | The platform's command line, for you and for your pipelines | [sform & CI](cli) |
| `sform run` | comes with `sform` | Your app in any language starts with its configuration in the environment | [Node & Python](node-python) |
| The GitHub Action | `uses:` in a workflow | A resolved configuration in the environment of a GitHub Actions job | [sform & CI](cli#the-github-action) |
| The MCP server | an address of your deployment | Your AI assistant browses the catalog as you, and edits it where the deployment allows | [AI assistants](mcp) |

Hosting the platform yourself? The `2sInitDb` tool (`42.Platform.Storyteller.DbCreator`) creates and seeds the database. Everybody else can forget it exists.

## Getting the bits

::: warning The current packages aren't published yet
The .NET libraries aren't on [nuget.org](https://www.nuget.org/) yet, and the `sform` there and the TypeScript SDK on npm are from 2024. Until we publish new ones, build them from the [source](https://github.com/akobr/mono.me). It is the first point of the [road map](../road-map#what-is-next).
:::

For `sform` on your own computer:

1. Clone the repository with its whole history, so without `--depth`: the version of the package is computed from it. You need the .NET 10 SDK, 10.0.401 or newer.
2. In `src/Platform/Cli/src/app.config.json`, set `general.baseUrl` to the address of your platform, `https://api.2s.42for.net/api` for the hosted one, and delete the section `authentication`. Both point to a local test platform.
3. In the root of the repository, build the tool and install it:

```bash
dotnet pack src/Platform/Cli/src
dotnet tool install 42.Platform.Cli --global --prerelease
```

In a pipeline, follow [Until sform is published](/cli/github-action#until-sform-is-published).

For the .NET libraries, run `dotnet pack` for each project that [our release packs](https://github.com/akobr/mono.me/blob/main/.github/workflows/Platform.Storyteller.Sdk-release.yml). The packages land in the folder `.artifacts` of the repository. Add that folder as a source once, with `dotnet nuget add source <folder>`, and `dotnet add package` with `--prerelease` finds them.

Once they are out, new versions arrive as prereleases first: `--prerelease`, as in the commands of this guide, gets the newest.

Every .NET package targets .NET 10. The packages are released together, so keep their versions together too: let `Hosting` bring `Configuration`, rather than updating one of them on its own.

## Where next

- **New here?** The [quick start](quick-start) walks through everything once.
- **Just want configuration?** The [configuration provider](configuration) is two lines of code.
- **Not a .NET person?** [Node & Python](node-python) needs no line of code at all.
- **Lost?** The [cheat sheet](cheat-sheet) has every variable, every type code and the answers to "why does it say 403".
- **Updating the packages?** The [release notes](release-notes) name what behaves differently, and how to go back.
