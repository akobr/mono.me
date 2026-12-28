# Good habits

## The structure is the key

The structure is the main sauce in a mono-repository. It is essential to have it correct from the beginning. My mono repository is constructed from **worksteads** and **projects**, please read the [structure](./structure.md) document for more information.

## Unit testing

I highly recommend using the TDD development approach. `mrepo new project` asks for a test framework and creates a test project next to the code, in the folder `test`.

| Framework | Package in the new test project | Runs with |
| -- | -- | -- |
| [xUnit](https://xunit.net/) | `xunit` 2, `xunit.runner.visualstudio` | `dotnet test` as it is |
| [NUnit](https://nunit.org/) | `NUnit`, `NUnit3TestAdapter` | `dotnet test` as it is |
| [TUnit](https://tunit.dev/) | `TUnit` | the Microsoft.Testing.Platform, which has to be switched on |

All of them are great. For simplicity, I recommend using xUnit, which is more lightweight and will force you to use good practices. Pick one framework for the whole repository.

The new test project is empty. Add a reference to the tested project first, in the folder of the project:

```bash
dotnet add test reference src
```

**TUnit** needs one more setting, because `dotnet test` of the .NET 10 SDK runs it only with the Microsoft.Testing.Platform. Select this runner in `global.json`:

```json
"test": { "runner": "Microsoft.Testing.Platform" }
```

- It counts for the whole repository, so the xUnit 2 and NUnit projects from the tool do not run with it.
- `mrepo build --test` then works in a project, but not in a workstead, because this runner does not know `Directory.Build.proj` files. Run several test projects at once with a solution: `dotnet test --solution <file>`.

## Configuration for toolset

- .editorconfig
- .gitattributes
- .vsconfig
- global.json
- mrepo.json
- nuget.config
- stylecop.json
- version.json

> Use all tools out there which can simplify your life and make your work more comfortable. I recommend using [EditorConfig](https://editorconfig.org/) for code styling, [GitAttributes](https://git-scm.com/docs/gitattributes) for better git management, [VsConfig](https://learn.microsoft.com/en-us/visualstudio/install/import-export-installation-configurations) for IDE configuration, [GlobalJson](https://docs.microsoft.com/en-us/dotnet/core/tools/global-json?tabs=netcore3x) for SDK versioning, [NuGet.Config](https://docs.microsoft.com/en-us/nuget/reference/nuget-config-file) for NuGet configuration, etc.

## Technical documentation

The code should be self-documenting, but some overview technical documentation is always helpful and should be created and managed in the same way as source code (*by git*). Place it into the `docs` folder next to the `src` folder and follow the same structure as the code itself.

A static site generator can make a website from the same files. The website of this repository, in `docs/42for.net`, is built by [VitePress](https://vitepress.dev/). Others worth looking at are [Jekyll](https://jekyllrb.com/), [Hugo](https://gohugo.io/), [Eleventy](https://www.11ty.dev/), [Nikola](https://getnikola.com/), and [Statiq Web](https://www.statiq.dev/web).

## Code standards

It's good to use some library to force the same code standards in the entire team or company. In a mono-repository, it is even easier because this needs to be configured just once, and all new worksteads will automatically adapt to it. How it works and how to change a rule is described in [coding standards](coding-standards.md).

> Recommended configuration is to use [StyleCop](https://github.com/DotNetAnalyzers/StyleCopAnalyzers) for code styling rules, and [Sonar](https://rules.sonarsource.com/csharp) as an excellent tool against code smells and vulnerabilities.

By default, the rules are processed and evaluated on each build. If your mono-repo overgrows, I recommend using [pre-commit](https://pre-commit.com/) and running release build on it and keeping debug builds minimal.

## Conventional commit messages

For smooth releases and the possibility to generate release notes automatically, you should use the concept of [conventional commits](https://www.conventionalcommits.org/en/v1.0.0/). Even the git history would be cleaner and more readable. The rules are in [commit messages](commit-messages.md).

> The CLI tool uses the conventional commits for subsequent version detection and release notes generation.

## Work with the flexibility of MsBuild

MsBuild can be a powerful and flexible tool when you know how to use it. One of the excellent features is the usage of automatically processed directory `props` and `targets` files during the build. Please read the official documentation about them.

- Directory.Build.props
- Directory.Build.targets

If you need to implement any custom steps during the build or somehow affect the build properties, I recommend [using them](https://docs.microsoft.com/en-us/visualstudio/msbuild/customize-your-build?view=vs-2022#directorybuildprops-and-directorybuildtargets).

> These files are used in the monorepo to force the versioning, centralized package system and code analyzers.

The file from `mrepo new repository` has the property `RepoRoot`, the root of the repository. The rest of this section is about this repository, mono.me. Skip it when you do not use mono.me as a git submodule.

The root `Directory.Build.props` of mono.me knows two roots:

- `RepoRoot` is the root of the repository that builds the project. The relative project paths, the `.artifacts` output and the docs `package-readme.md` come from it.
- `MonoMeRoot` is always the folder of the root `Directory.Build.props` itself. The shared build files come from it: `stylecop.json`, `src/.stylecop/GlobalStylecopSuppressions.cs`, the package icon `.asset/42logo-128.png`, and `LICENSE` and `THIRD-PARTY-NOTICES.md`, which every package carries next to the `PackageLicenseExpression` (MIT) and the `Authors` of the same file. A repository that imports the props for code of another owner or under another license overrides all four. `PackageLicenseExpression` and `Authors` go after the import, because the props set them without a condition and would replace an earlier value. `PackLicenseTextPath` and `PackThirdPartyNoticesPath` name the two files and may go before or after it. The props also give the 2S Platform's projects (`src/Platform/` and `src/Libraries/Platform/Storyteller/`) their `Company` and `Copyright`, but only while `RepoRoot` is `MonoMeRoot`, so the projects of an importing repository keep their own.

Within this repository both are the same folder. Another repository can keep mono.me as a git submodule and build its own projects with the same rules. Its `Directory.Build.props` sets `RepoRoot` to its own root and then imports `mono.me/Directory.Build.props`, and its `Directory.Packages.props` imports `mono.me/Directory.Packages.props`. Set `RepoRoot` as a normal property before the import, never as a global property (`-p:` or a `.rsp` file). A global property would flow into the referenced mono.me projects and give them the wrong root.

## Centralized artifacts

It is nice to have one centralized place where all NuGet packages are stored. This folder can be easily used as a source for continuous deployment systems or as a local NuGet feed for a different repository. For these needs, the monorepo has the `.artifacts` folder in the root.

## Separate human and machine view

I recommend to split machine and human views of a mono-repo. The solution files should be used only for developers itself, where you can have solution files as many as you need. Another great idea is to have one large solution with all the content and then define [solution filters](https://learn.microsoft.com/en-us/visualstudio/ide/filtered-solutions) in each workstead where it is required, this approach can help you to solve most of the issues about a large mono-repo and IDEs.

The machine view is made of `Directory.Build.proj` files, one in `src` and one in each workstead. Each of them is a project of the [Microsoft.Build.Traversal](https://github.com/microsoft/MSBuildSdks/tree/main/src/Traversal) SDK. It builds nothing itself, it only lists other projects:

```xml
<Project Sdk="Microsoft.Build.Traversal">
  <ItemGroup>
    <ProjectReference Include="**\*.*?proj" />
  </ItemGroup>
</Project>
```

The pattern finds every project below the file, so a new project is in the machine view as soon as it exists. Nobody has to add it anywhere, and no solution file can be forgotten. The projects are built in the right order and in parallel, because MSBuild knows their references.

- `mrepo build` uses these files, when the feature `build-traversal` is on, see [building](building.md). `mrepo new workstead` creates the file.
- Without `mrepo` it is the same: `dotnet build src` builds everything, `dotnet build src/Shop` one workstead.
- The version of the SDK is in `global.json`, under `msbuild-sdks`.
- To leave a project out, remove it below the `Include` line, and in every file above it as well, because the file in `src` finds all projects too: `<ProjectReference Remove="Legacy/**" />` in `src/Shop/Directory.Build.proj` and `<ProjectReference Remove="Shop/Legacy/**" />` in `src/Directory.Build.proj`.
- A different set of projects for one operation or purpose is a file with another name, such as `Directory.Test.proj` or `Directory.Build.nightly.proj`. It needs another pattern, see [profiles](building.md#profiles).

## Details belong into the configuration

What is special about a workstead or a project should be written in one place, where both people and tools can read it. This place is [`mrepo.json`](mrepo-json.md):

- a **script** for everything that has to be done by hand otherwise, so that the command is the same for everybody and in CI/CD,
- a **description** of an item, which `mrepo info` shows,
- a **dependency** that no project file knows, such as a web application that needs a file of an API, see [triggers](triggers.md#which-items-are-affected),
- an **event** for each build and deployment, instead of a new workflow file, see [triggers](triggers.md#configuration).

Add an entry only for what differs. A project without an entry works too, and a short file is a sign that the [structure](structure.md) is good.
