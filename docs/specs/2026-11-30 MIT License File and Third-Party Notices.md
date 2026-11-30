# MIT License File and Third-Party Notices

Linear: [424-337](https://linear.app/424fun/issue/424-337/add-the-mit-license-file-to-the-repository)

## Problem

The code of this repository is MIT. The NuGet packages (`PackageLicenseExpression`), the npm packages (`"license": "MIT"`), the footer of 42for.net, the motivation page and the 2S home page say so. But the repository has no `LICENSE` file, so GitHub shows no license. Without one, a careful company must assume that it may not use the code. It also weakens the best answer to "what happens if you disappear?": everyone may host the platform on their own.

MIT covers only what the author wrote. The repository also holds parts written by others, and some of them carry no notice. Several snippets come under terms that MIT cannot pass on: Stack Overflow answers (CC BY-SA) and W3Schools examples (all rights reserved). A license file that claims the whole tree would be wrong about them.

## Current State

### Statements of the license

| Where | What it says |
|---|---|
| `Directory.Build.props:21-22` | `PackageLicenseExpression` `MIT`, `Authors` `Ales Kobr`. No project overrides them. No package holds a license text. |
| `src/Platform/Storyteller/sdk.typescript/src/package.json:5-6` | `"license": "MIT"`, `"author": "Ales Kobr"`. The tarball holds `dist` only (`"files"`), so no license text. |
| `src/Platform/ui.admin/src/package.json:5-7` | Private, MIT. Not published. |
| `docs/42for.net/package.json` | No license field. Not published. |
| `src/Platform/GitHubAction/LICENSE` | MIT, `Copyright (c) 2026 Ales Kobr` (the action is released into a repository of its own). |
| `src/Platform/Storyteller/Mcp/src/Mcp.csproj` | The SDK derives the image label `org.opencontainers.image.licenses` from `PackageLicenseExpression`. |
| `src/Platform/Storyteller/Api.Functions/src/OpenApi/OpenApiConfigurationOptions.cs:17-21`, `Api.Web/src/Program.cs:94-98` | `info.license` of the OpenAPI document: `MIT License`. |
| `docs/42for.net/.vitepress/config.mjs:166-169` | Footer: "Released under the MIT License.", "Copyright © 2024 Ales Kobr". |
| `docs/42for.net/motivation.md:106`, `monorepo/introduction.md:13` | "open-source code under an MIT license". |
| `docs/2s.42for.net/site/index.html:38,267` | "Open source (MIT)". The footer links GitHub, not the license. |
| `README.md` | No word about a license. Neither do the 12 `package-readme.md` files. |

They agree. Only the license text is missing.

### Parts from others

A sweep of the 6,068 tracked files (attribution markers, license headers, Stack Overflow and blog links, binaries and assets, data sets, test suites, each lead checked against its upstream) found:

**Already noticed next to the part**

- `src/Platform/Storyteller/Binding.JsonE/src`: source copy of JsonE.Net 3.0.1 (json-everything), MIT, `.NET Foundation and Contributors`, with `LICENSE` and `VENDORED.md`.
- `src/Platform/Storyteller/Binding.JsonE/test/Specification/specification.yml`: the json-e specification suite (commit `6d7b7af`), MPL-2.0, with `LICENSE-json-e.txt`. Its upstream and commit are recorded only in a review, not in the folder.
- `docs/2s.42for.net/site/fonts`: Inter and JetBrains Mono, SIL OFL 1.1, with their license files.

**Held without a notice**

| Part | Upstream | License |
|---|---|---|
| `src/c0ded0c/PlantUml/src/Library/*.cs` (6 files) | PlantUmlClassDiagramGenerator 1.2.3 (`126e745`) | MIT, `Copyright (c) 2015-2020 pierre3` |
| `src/c0ded0c/Core/src/Hashing/MurmurHash3.cs` | Grassfed.MurmurHash3, made into a streaming hasher | MIT, `Copyright (c) 2017 Jud White` |
| `src/Crumble/Runtime.Core/src/MurmurHash3.cs`, `src/Crumble/SourceGenerator.Orleans/src/MurmurHash3.cs` | MurmurHash.Net (`Hash32`) | MIT, `Copyright (c) 2019 Evgeny Yuryev` |
| `src/Platform/Storyteller/Binding.JsonE/test/Specification/more-tests.yml` | json-everything's extra JSON-e cases | MIT, `.NET Foundation and Contributors` (the folder only has the MPL text) |
| `.packages/*.nupkg` | A custom build of Azure/azure-functions-openapi-extension (PR #646) | MIT, `Copyright (c) Microsoft Corporation.` |
| The same `OpenApi.Core` DLL | Swagger UI 3.44.0, embedded as resources | Apache-2.0, `Copyright 2020 SmartBear Software Inc.` |
| `docs/42for.net/.vitepress/theme/_42styles.css:1-36` | The sponsor strip of the Vue.js docs home page | MIT, `Copyright (c) 2019 vuejs` (vuejs/docs moved to CC BY 4.0 later) |
| `.editorconfig`, `[*.{cs,vb}]` analyzer block, and the mrepo template `DotEditorConfigT4.tt` | dotnet/aspnetcore's `.editorconfig` | MIT, `.NET Foundation and Contributors` |
| `src/Platform/Aspire.ServiceDefaults/src/Extensions.cs`, `src/Crumble/Playground/Aspire.ServiceDefaults/src/Extensions.cs` | The Aspire service defaults template | MIT, `.NET Foundation and Contributors` |
| `.gitignore` and the mrepo templates `DotGitIgnoreT4.tt` | github/gitignore `VisualStudio.gitignore` | CC0-1.0 |
| `src/Crumble/Playground/Development/src/wwwroot/index.html` | The W3.CSS "Cafe" template | W3Schools template terms: free to use in any project |
| `src/Platform/Storyteller/conformance/project-settings.json` (`timeZones`) | tz database 2026f | Public domain |
| `src/Platform/ui.admin/src/app/utils/type-appearance.ts`, `main.css`, `Cli/src/Output/TypeColors.cs` | Tailwind CSS default palette (color values) | MIT, `Copyright (c) Tailwind Labs, Inc.` |
| Test JWKs in `Backend.Core/test/FederationValidationTests.cs`, `Api.Functions/test/FederationHttpTests.cs`, `Access.Certificates/testint/FederationPersistenceTests.cs` | The example keys of RFC 7515 A.3 and RFC 7517 A.1 | IETF Trust; public-key values |
| `src/Libraries/Utils/Async/src/AsyncLazy.cs` | Stephen Toub's `AsyncLazy<T>` idiom | No license; a few lines of a well-known idiom |

**Under terms that MIT cannot pass on**

| Part | Source | Terms |
|---|---|---|
| `src/c0ded0c/MsBuild/src/SymbolExtensions.cs` (`GetFullMetadataName`, `IsRootNamespace`) | A Stack Overflow answer | CC BY-SA 4.0. Nothing calls it. |
| `GetRelativePath` in `src/Monorepo/Cli/src/Extensions/PathExtensions.cs` and `src/c0ded0c/Core/src/Extensions/PathExtensions.cs` | A Stack Overflow answer (`Uri.MakeRelativeUri`) | CC BY-SA 3.0. mrepo uses it for item identifiers (`Identifier.Humanized`, forward slashes) and records; c0ded0c doesn't call it. |
| `URL_TEMPLATE` in `src/Monorepo/Cli/src/ConventionalCommits/ConventionalParser.cs:9` | The top Stack Overflow URL regex, without `ftp` | CC BY-SA 4.0 |
| `docs/42for.net/.vitepress/theme/_42styles.css:38-138` | W3Schools tooltip and bottom modal examples | All rights reserved; no verbatim or commercial copying. The tooltip rules are unused; the modal serves `platform/overview.md` through `public/tooltips.js`. |
| Two comments and the global properties of `MSBuildWorkspace` in `src/c0ded0c/MsBuild/src/Processing/MsBuildProjectProcessingMiddleware.cs:179-197` and `src/Monorepo/Repo.Generator/src/MsBuild.cs:84-102` | Source Browser's `SolutionGenerator` | Apache-2.0. The properties are the names MSBuild defines; the comments are the expression. |

**Trademarks**

- `docs/42for.net/huddlestock_white.svg`: the Huddlestock logo ("Proudly powering" on the 42for.net home page).
- The Microsoft icon inside the vendored packages.
- Cetris describes itself as "a Tetris game"; Tetris is a trademark of The Tetris Company.

**Dependencies** are restored, not held, so they are outside the license file. A few have terms worth knowing:

- FluentAssertions is pinned to `[7.2.2]`, the last Apache-2.0 line; 8.x is under the Xceed Community License.
- JsonLogic, JsonPatch.Net and Json.More.Net (json-everything) are MIT as source, but their NuGet binaries carry the Open Source Maintenance Fee EULA. JsonPatch.Net reaches the deployed API and DbCreator. JsonE.Net is the reason for the vendored source copy.
- `Microsoft.VisualStudio.Azure.Containers.Tools.Targets` (both API projects; build time) and `Microsoft.Testing.Extensions.CodeCoverage` (through TUnit; the automation tests) are under Microsoft license terms.
- QuikGraph (MS-PL) and LibGit2Sharp's native libgit2 (GPL-2.0 with the linking exception) in `Repo.Generator`.
- axe-core (MPL-2.0; e2e tests) and lightningcss (MPL-2.0; build tool) on the npm side. The admin UI bundles the Fontsource fonts (OFL-1.1).
- NBuilder 6.1.0 is in the catalog but no project uses it. Its nuspec still points to the LGPL, while upstream has been MIT since 2016.

**Unknown origin:** `src/Crumble/Playground/Development/src/wwwroot/gear-icon.png`, the favicon of the Crumble playground's local page. Nothing in it or its history names a source.

## Proposed Changes

### 1. `LICENSE`

The MIT text as GitHub's template has it, so GitHub detects it:

```
MIT License

Copyright (c) 2021-2026 Ales Kobr
```

2021 is the year of the first commit. The line names the author, as `Authors`, the GitHub Action's `LICENSE` and the docs footer already do. The file covers the repository except what `THIRD-PARTY-NOTICES.md` lists.

### 2. The license wherever it is named

- **`README.md`.** A "License" section: MIT, a link to `LICENSE`, and the parts from others in `THIRD-PARTY-NOTICES.md`.
- **NuGet packages.** `Directory.Build.props` packs `LICENSE` and `THIRD-PARTY-NOTICES.md` into every packable project, next to the icon and the readme. The expression stays (NuGet shows it). The notices travel with the binaries that hold the copied MIT code (c0ded0c, Crumble, Binding.JsonE) and with the tools that bundle them.
- **npm SDK.** A `prepack` script (`scripts/copy-license.mjs`) copies the root `LICENSE` into the package folder, so the tarball has it (npm always packs `LICENSE`). The copy is git-ignored. The SDK holds no code from others.
- **`docs/42for.net/package.json`.** `"license": "MIT"`, like the other two.
- **42for.net footer.** The message links "MIT License" to `LICENSE` on GitHub. The copyright line becomes `Copyright © 2021-2026 Ales Kobr`, the same as the file.
- **Motivation page.** "an MIT license" links to `LICENSE`.
- **2S home page footer.** A "MIT License" link to `LICENSE` next to "GitHub".

### 3. `THIRD-PARTY-NOTICES.md`

At the root, named so GitHub's license detection ignores it. Sections:

1. **Code and content from others**, one entry each: the paths, the upstream with its version or commit, what was changed, the license and the copyright line. Every MIT entry carries the full MIT text with its own copyright line. Apache-2.0, MPL-2.0 and OFL-1.1 entries point to the full text kept next to the part.
2. **Data and test material**: the tz database, the Tailwind palette, the RFC example keys.
3. **Trademarks**: names and logos of others belong to their owners and are not under the MIT license (Huddlestock, Microsoft, Tetris).
4. **Dependencies**: restored, not held; each under its own license. The list of section "Dependencies" above.

### 4. Notices next to the parts

- `src/c0ded0c/PlantUml/src/Library/LICENSE`: the upstream MIT text. Its `README.md` gets the commit and the license.
- The three `MurmurHash3.cs` files: a header with the upstream URL, the copyright line, "MIT" and what was changed (Grassfed's file also had the public-domain origin of MurmurHash3, Austin Appleby's smhasher).
- `src/Platform/Storyteller/Binding.JsonE/test/Specification/README.md`: `specification.yml` from json-e at `6d7b7af` (MPL-2.0, `LICENSE-json-e.txt`); `more-tests.yml` from json-everything at `8b8ab34` (MIT, `../../src/LICENSE`; its header comment is json-e's). `VENDORED.md`'s re-sync step 5 says to update the commit there instead of in the specification's header, which is upstream's.
- `.packages/README.md`: a "Licenses" paragraph (MIT, Microsoft; Swagger UI 3.44.0 inside `OpenApi.Core`, Apache-2.0) and `.packages/swagger-ui-LICENSE.txt` with Swagger UI's license as published at `v3.44.0`.
- `_42styles.css`: a comment that the sponsor strip follows the Vue.js docs home page (MIT, `Copyright (c) 2019 vuejs`).
- `.editorconfig` and `DotEditorConfigT4.tt`: a comment that the analyzer block comes from dotnet/aspnetcore (MIT).
- `AsyncLazy.cs`: a comment naming Stephen Toub's post.

### 5. Replace what MIT can't cover

- **`SymbolExtensions.cs`.** A new `GetFullMetadataName`, written from Roslyn's model: namespaces joined by `.`, a nested type after its containing type with `+`, every name its `MetadataName` (so generic arity is kept). Same signature; nothing calls it.
- **`GetRelativePath`** (both copies): `Path.GetRelativePath(relativeTo, path)` with `\` replaced by `/`, so mrepo's identifiers stay as they are (`src/Platform/...`). Same signatures. Empty input still gives an empty string.
- **`URL_TEMPLATE`.** An own pattern: `http` or `https`, then everything up to white space or a bracket or quote, without trailing punctuation. Checked against sample commit messages before and after.
- **`_42styles.css`.** The unused tooltip rules go. The modal is restyled in own rules (`inset`, one `animation` each, own keyframe names). It still covers the page, slides the panel up from the bottom and fades in. Without `!important`, so the reduced-motion setting of VitePress applies.
- **MSBuild workspace properties.** The two comments are rewritten in own words; the properties stay, because they are the names MSBuild and Roslyn define.

### 6. Not changed here

- **The copyright holder.** The line follows today's package metadata. If it changes, it changes in `LICENSE`, `Authors`, the GitHub Action's `LICENSE` and the docs footer together.
- **Dependencies.** No dependency changes. The json-everything EULA and the unused NBuilder entry are follow-ups for the owner.
- **Huddlestock logo and the gear icon.** Listed. Whether the logo may stay, and where the icon comes from, is for the owner to confirm.
- **The Linear label Premium.** Its new meaning is recorded in Linear (the label's description), not in the repository.

### 7. Verification

- GitHub's license API (`gh api repos/akobr/mono.me/license`) answers `mit` after the merge; before, the file is byte-compared with `gh api licenses/mit`.
- `dotnet build` of the touched projects (c0ded0c, Monorepo, Crumble, `Libraries/Utils/Async`); `dotnet pack` of one project shows `LICENSE` and `THIRD-PARTY-NOTICES.md` in the package.
- `npm pack --dry-run` in the SDK lists `LICENSE`.
- The 42for.net site builds; the platform overview's modal opens and closes.
- A throwaway check of the old and new `GetRelativePath`, `GetFullMetadataName` and URL pattern on sample inputs.
