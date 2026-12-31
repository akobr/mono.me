# [42for.net](https://42for.net) (akobr/mono.me)

![logo of 42for.net](.asset/42logo-128.png "42for.net")

Welcome to my mono-repository. The vault of my all small and bigger projects which I try to maintain and expand.

## 2S Platform

**Configuration that knows your business.** See [2s.42for.net](https://2s.42for.net), or sign up at [app.2s.42for.net](https://app.2s.42for.net).

2S is a hosted configuration service. It keeps a small model of your business: your modules, your customers, who uses what, and in which environment. You write plain JSON on the parts of that model, and each application reads one finished document. A default is written once, and so is the exception for one customer.

```text
rst.invoicing                          currency: "EUR", retries: 3    the module
sbt.northwind                          residency: "EU"                the customer
exe.northwind.invoicing.production     retries: 5                     this one setup

The application reads                  { "currency": "EUR", "retries": 5, "residency": "EU" }
```

A .NET service follows a change while it runs. Every other program reads the same document over HTTP or with the command line, and an AI assistant can explain where a value comes from.

**Start here**

- [Quick start](https://42for.net/platform/documentation/quick-start): five steps to a .NET service whose options change while it runs
- [Introduction](https://42for.net/platform/introduction): the problem it solves, and how you use it
- [Developer guide](https://42for.net/platform/documentation/): the libraries for .NET and TypeScript, the formats and the MCP server
- [Live demo](https://42for.net/platform/live-demo): a read-only project that you can join with an account
- [Road map](https://42for.net/platform/road-map): what works today, what comes next, and what is only an idea

The platform is in early access. It is free to use while we shape its prices, and it has no service level agreement yet. Questions? Write to [hello@42for.software](mailto:hello@42for.software).

**Where the code is** (in code, 2S is called *Storyteller*)

| Folder | What is in it |
| --- | --- |
| [src/Platform/Storyteller](src/Platform/Storyteller) | the service: its API, storage, access and secrets, the [MCP server](src/Platform/Storyteller/Mcp), and the SDKs for [C#](src/Platform/Storyteller/Sdk.NSwag) and [TypeScript](src/Platform/Storyteller/sdk.typescript) |
| [src/Libraries/Platform/Storyteller](src/Libraries/Platform/Storyteller) | the .NET libraries: the configuration provider, hosting and Aspire (see [Packages](#packages)) |
| [src/Platform/Cli](src/Platform/Cli) | `sform`, the command line |
| [src/Platform/ui.admin](src/Platform/ui.admin) | the admin UI |
| [src/Platform/GitHubAction](src/Platform/GitHubAction) | the GitHub Action that gives a workflow its configuration |
| [src/Platform/Deployment](src/Platform/Deployment) | the templates of the Azure environment |
| [docs/Platform/Storyteller](docs/Platform/Storyteller) | the reference, with every detail |

To run the platform on your computer, follow [Local development](docs/Platform/Aspire.Host/local-development.md).

## Projects

- [2S Platform](#2s-platform): configuration that knows your business
- [Monorepo](docs/Monorepo/README.md): suggestions around a mono-repository approach + some helpful tooling
- [Crumble](docs/Crumble/concept.md): event-driven and scheduled jobs as plain C# methods, which run on Orleans; not released yet
- [c0ded0c](src/c0ded0c): documentation and diagrams from the code of a .NET solution; an early prototype of [codedoc](https://42for.net/codedoc/introduction)
- [Texo](src/Texo): universal text-based user interface for any type of application
- [Cetris](src/Games/Cetris): a Tetris game for command-lines
- [Packages](#packages): reusable .NET libraries

### Packages

The full name of each package starts with `42.`. Only [42.CLI.Toolkit](https://www.nuget.org/packages/42.CLI.Toolkit) is on NuGet.org so far; the others are built from this repository.

**2S Platform**, for .NET applications that read their configuration from [the platform](#2s-platform):

- [Platform.Storyteller.Configuration](docs/Libraries/Platform/Storyteller/Configuration/package-readme.md): loads a configuration into `IConfiguration` and follows its changes
- [Platform.Storyteller.Configuration.KeyVault](docs/Libraries/Platform/Storyteller/Configuration.KeyVault/package-readme.md): resolves the secret references of a configuration in Azure Key Vault, with the application's own identity
- [Platform.Storyteller.ConfigurationFormats](docs/Libraries/Platform/Storyteller/ConfigurationFormats/package-readme.md): renders a configuration as flat JSON, Spring Boot properties, a `.env` file or YAML
- [Platform.Storyteller.Hosting](docs/Libraries/Platform/Storyteller/Hosting/package-readme.md): tells a process who it is in the model, and lists or watches the other parts of it
- [Platform.Storyteller.Aspire.Hosting](docs/Libraries/Platform/Storyteller/Aspire.Hosting/package-readme.md): passes the platform's address, key and credential from an Aspire AppHost to the processes it starts

**[tHolistic](docs/Libraries/Testing/UI.Automation/tholistic.md)**, a testing platform that checks a deployed product from the outside, through its UI, its command line and its API, and keeps the evidence of each run. It runs on Playwright and TUnit. Start with the [development guide](docs/Libraries/Testing/UI.Automation/guide/readme.md).

- [Testing.UI.Automation.Abstractions](docs/Libraries/Testing/UI.Automation.Abstractions/package-readme.md): the contracts of test cases, results, test management and recording stores
- [Testing.UI.Automation.Runtime](docs/Libraries/Testing/UI.Automation.Runtime/package-readme.md): settings, browsers, test users and data, artifacts, reporting and recordings
- [Testing.UI.Automation.Runtime.TUnit](docs/Libraries/Testing/UI.Automation.Runtime.TUnit/package-readme.md): the base classes and attributes for tests in TUnit
- [Testing.UI.Automation.Reporting.Testiny](docs/Libraries/Testing/UI.Automation.Reporting.Testiny/package-readme.md): reports runs and publishes recordings to Testiny
- [Testing.UI.Automation.Reporting.Repository](docs/Libraries/Testing/UI.Automation.Reporting.Repository/package-readme.md): keeps the test cases as Markdown files in the repository
- [Testing.UI.Automation.Storage.AzureBlob](docs/Libraries/Testing/UI.Automation.Storage.AzureBlob/package-readme.md): stores the recordings in Azure Blob Storage
- [Testing.UI.Automation.Review.Anthropic](docs/Libraries/Testing/UI.Automation.Review.Anthropic/package-readme.md): lets Claude review whether a recording proves the steps of its test case

**Other libraries**

- [CLI.Toolkit](docs/Libraries/CLI/Toolkit/readme.md): handy toolkit for a fancy CLI application
- [Functional.Monads](src/Libraries/Functional/Monads): `Maybe`, `IEither` and the interfaces of functors and monads
- [Functional.Monads.Trees](src/Libraries/Functional/Monads.Trees): trees and binary trees that a function can map
- [Roslyn.Compose](src/Libraries/Roslyn/Compose): finds and changes classes, members and methods in C# code with Roslyn
- [Structures.Graph](src/Libraries/Structures/Graph): directed and undirected graphs, with breadth-first and depth-first search and Dijkstra's shortest path
- [Testing.System.IO.Abstractions.Trace](src/Libraries/Testing/System.IO.Abstractions.Trace): file systems for `System.IO.Abstractions` that log each call, or that only read
- [Utils.Async](src/Libraries/Utils/Async): a lazy value and a cached value that are computed asynchronously
- [Utils.Configuration.Substitute](src/Libraries/Utils/Configuration.Substitute): replaces references such as `@(name, source)` in the values of `IConfiguration`
- [Utils.Configuration.Substitute.KeyVault](src/Libraries/Utils/Configuration.Substitute.KeyVault): takes these values from Azure Key Vault

## License

The code is under the [MIT License](LICENSE). A few parts come from others and keep their own licenses; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists them.

The copyright of one part is being transferred:

- **The 2S Platform**, that is `src/Platform/` and `src/Libraries/Platform/Storyteller/` with their documentation and workflows, and the `42.Platform.*` packages built from them, is being transferred from Ales Kobr to **42for Software AB**. Until the transfer is signed, Ales Kobr holds its copyright. Once it is signed, the platform's own license files name 42for Software AB for the years 2024-2026, the years of the platform's code: the GitHub Action's `LICENSE`, a `LICENSE` of the platform that the `42.Platform.*` packages pack in place of the root one, and their `Copyright`. The root `LICENSE`, which every other package packs, keeps naming Ales Kobr alone.
- **Everything else** stays with **Ales Kobr**, among it `mrepo`, Crumble, `codedoc`, Texo, the other libraries (also `42.CLI.Toolkit`, `42.Utils.Async` and `42.Testing.*`, which the platform uses) and the shared build files.

Every part is published under the MIT License before and after the transfer, so the transfer changes nothing for those who use the code.

## Main motos

> There's no wrong time to rock! 🎸

and

> Simplicity is the ultimate sophistication.
> *-- Leonardo da Vinci*
