# MIT License File and Third-Party Notices

## Overview

This review covers the implementation of [MIT License File and Third-Party Notices](../2026-11-30%20MIT%20License%20File%20and%20Third-Party%20Notices.md) (Linear [424-337](https://linear.app/424fun/issue/424-337/add-the-mit-license-file-to-the-repository)).

- **What changed.** The repository has a root `LICENSE` with GitHub's MIT text, so GitHub can show the license. Every NuGet package and the npm SDK carry it. The README, 42for.net and the 2S home page link to it. `THIRD-PARTY-NOTICES.md` lists what the repository holds from others, with licenses, copyright lines and the full MIT texts. Snippets under terms that MIT cannot pass on were written anew.
- **How it was found.** The parts from others come from a sweep of the 6,068 tracked files from four angles: source code, assets and binaries, data and test suites, and license statements with dependencies. Each lead was checked against its upstream, and a final pass looked for gaps. After the implementation, an independent review of the diff checked the notices, the code and completeness, and a skeptic re-checked each finding. Section 8 lists what it changed.
- **Commits:** `4b2277b33` (the spec), `e8c890630` (phase 1: the license), `2b5f3a54b` (phase 2: the notices), `d0b48acf7` (phase 3: the replaced snippets), `2cd49ac03` (the fixes from the review).

## What Was Done

### 1. `LICENSE`

- The text is GitHub's MIT template (`gh api licenses/mit`) with `2021-2026` and `Ales Kobr`. The committed file is byte-identical to the filled-in template, without the extra trailing newline of the first commit.
- The copyright line follows `Authors` in `Directory.Build.props`, the GitHub Action's own `LICENSE` and the docs footer.

### 2. The license wherever it is named

- **`README.md`.** A "License" section links `LICENSE` and `THIRD-PARTY-NOTICES.md`.
- **NuGet.** `Directory.Build.props` packs `LICENSE` and `THIRD-PARTY-NOTICES.md` at the package root of every packable project, next to the icon. `PackageLicenseExpression` stays `MIT`. A test pack of `42.Utils.Async` and `42.c0ded0c.PlantUml` shows both files and no NuGet warning.
- **npm SDK.** `scripts/copy-license.mjs` runs as `prepack` and copies the root `LICENSE` into `src/`. The copy is git-ignored. `npm pack --dry-run` lists `LICENSE`. The SDK README describes it.
- **`docs/42for.net/package.json`.** `"license": "MIT"`, also in the root entry of `package-lock.json` (where npm writes it). `npm ci --dry-run` accepts the lockfile.
- **42for.net.** The footer reads "Released under the [MIT License](LICENSE on GitHub)" and "Copyright © 2021-2026 Ales Kobr". The motivation page links "MIT license" to the same file.
- **2S home page.** The footer has a fourth link, "MIT License". `footer nav` now wraps (`flex-wrap: wrap; gap: .5rem 1.4rem`). At 360 px the four links fit on one row with no horizontal scroll.
- **Not in the plan:** `CLAUDE.md` names `LICENSE` and `THIRD-PARTY-NOTICES.md` in the structure tree and in the line about `Directory.Build.props`. It also has a rule for assistants: what is taken from others gets a row in the notices, and Stack Overflow or W3Schools snippets are not copied.

### 3. `THIRD-PARTY-NOTICES.md`

Its sections are "Code and content from others", "Data and test material", "Unknown origin", "Credits", "Trademarks", "Dependencies" and "License texts". Changes from the plan:

- **License texts** is its own section. It has one heading per MIT upstream with the upstream's exact text and its own copyright line: json-everything, the PlantUML generator, Grassfed.MurmurHash3, MurmurHash.Net, the Azure Cosmos DB .NET SDK, the Azure Functions OpenAPI extension, the Vue.js docs, ASP.NET Core, Aspire and Tailwind CSS. The table rows link to them. Apache-2.0 (Swagger UI), MPL-2.0 (json-e) and OFL-1.1 (the fonts) point to the texts kept next to the parts.
- **Rows added after the plan:**
  - Lucide icon names: ISC, Copyright (c) Lucide Icons and Contributors. Only the names are held.
  - `docs/2s.42for.net/site/styles.css` among the Tailwind palette paths.
  - The Cosmos DB serializer (section 8).
- **Credits** names Stephen Toub's `AsyncLazy<T>` post instead of listing it as a licensed part.
- **Unknown origin** lists `src/Crumble/Playground/Development/src/wwwroot/gear-icon.png`, so `LICENSE` does not claim it.
- **Dependencies** has the list from the spec. The libgit2 entry says that its bundled code keeps its own notices in `libgit2.license.txt`, instead of an incomplete list.

### 4. Notices next to the parts

- `src/c0ded0c/PlantUml/src/Library/LICENSE`: upstream's MIT text at `126e745`. The folder's `README.md` names the commit, the license and the changes: the namespace, and the batch generation (`StartBatchGeneration`, `GenerateInBatch`, `FinishBatchGeneration`).
- **The three `MurmurHash3.cs` files.** Each class has a doc comment with the upstream, the copyright line, "MIT" with a pointer to the full text, and the changes. The c0ded0c copy also names Austin Appleby's public-domain origin. Its `<summary>` had been left open and is now closed.
- `src/Platform/Storyteller/Binding.JsonE/test/Specification/README.md`: the two files, their upstreams and commits (`6d7b7af` for json-e and `8b8ab34` for json-everything), and their licenses. `VENDORED.md` step 5 now updates the commits there and in the root notices, instead of in the specification's header. That header is upstream's.
- **`.packages/README.md`** has a "Licenses" section:
  - Both packages are MIT, Microsoft.
  - Their icons are the Microsoft logo (`OpenApi.Core`) and the Azure Functions logo (`Worker.Extensions.OpenApi`).
  - Swagger UI 3.44.0 is embedded in the `OpenApi.Core` DLL. Its five resources and the version string were checked in the DLL. Its license is Apache-2.0, with a copy in `.packages/swagger-ui-LICENSE.txt`, byte-identical to `LICENSE` at `v3.44.0`. That tag has no `NOTICE` file.
  - The removal steps now include the license file and the rows in the root notices.
- **Credits in source:**
  - `_42styles.css`: the sponsor strip follows the Vue.js docs. They were MIT when the strip was copied on 2024-01-04; vuejs/docs moved to CC BY 4.0 on 2024-04-26.
  - The `.editorconfig` analyzer block: dotnet/aspnetcore. The same comment is in the mrepo template `DotEditorConfigT4.tt`, and its preprocessed `DotEditorConfigT4.cs` was edited the same way.
  - `AsyncLazy.cs`: Stephen Toub's post.

### 5. Replaced snippets

- **`SymbolExtensions.GetFullMetadataName`** (c0ded0c.MsBuild; nothing calls it) is now written from Roslyn's model. It recurses over `ContainingSymbol` and stops at the global namespace, a module or an assembly. A nested type is joined to its container with `+`, and every part uses its `MetadataName`. So `A.B.Outer`1+Inner` replaces the old `A.B.Outer<T>+Inner`, because the old code used display names for containing types. Its signature now takes `ISymbol?`.
- **`GetRelativePath`** (mrepo and c0ded0c) is `Path.GetRelativePath(relativeTo, path)` with `\` turned into `/`. A side-by-side run against the old `Uri.MakeRelativeUri` code on 14 Windows inputs gives the same result for every case mrepo uses: items, files in the repository, other drives, spaces, `#` and `%`, mixed separators and case. The differences:
  - The folder itself gives `.` instead of `../<name>`. `MonorepoDirectoryFunctions` resolves both to the repository record, and no item of `mrepo.json` is named either way.
  - A path ending in a separator gives `.` instead of an empty string.
- **The link pattern of `ConventionalParser`** is an own one:
  - `http` or `https`, a host with at least one dot, an optional port, and an optional path, query or fragment.
  - The path stops at white space, a bracket, a quote or a pipe.
  - A lookbehind drops trailing `.,;:!?*`.
  - On 24 sample messages it finds what the old pattern found. It differs only by keeping `;b` in `https://x.org/a;b` and an inner `*` (`https://x.com/a*b`), both valid URL characters. It has no nested quantifiers, so there is no catastrophic backtracking.
- **`_42styles.css`.** The unused tooltip rules are gone. The modal has its own rules: `inset: 0`, one `animation` each, and the keyframes `modal-appear` and `modal-rise` (a `translateY(100%)` slide). It has no `!important`, so VitePress's reduced-motion rule applies. A headless Chromium check on the built site:
  - A diagram node opens the panel at the bottom (`fixed`, from 594 to 900 px of a 900 px viewport), with the subject's text.
  - A click on the layer above closes it.
- **The MSBuild workspace properties** in c0ded0c.MsBuild and Repo.Generator: the two comments are in own words. The properties stay, because they are names that MSBuild and Roslyn define.

### 6. Not changed

- **Dependencies.**
  - The json-everything binaries (JsonLogic, JsonPatch.Net, Json.More.Net) carry the Open Source Maintenance Fee EULA. JsonPatch.Net reaches the API and DbCreator. The vendored `Binding.JsonE` still references `Json.More.Net`. Building them from their MIT source, as for JsonE.Net, is a follow-up.
  - NBuilder stays in the catalog as part of the documented toolbox. Its package metadata names the LGPL, while upstream is MIT.
- **Owner follow-ups.**
  - The Huddlestock logo stays on the 42for.net home page and is listed under Trademarks.
  - The gear icon is listed as of unknown origin.
- **Linear.** The label Premium has a new description in Linear, and the home page issue (424-358) no longer carries it.

### 7. Verification

- `LICENSE` is byte-identical to `gh api licenses/mit` with the year and the name filled in. GitHub's detection of the repository license can only be checked after the merge (`gh api repos/akobr/mono.me/license`).
- `dotnet build` (Debug) of these projects gives no errors and no new warnings, apart from mrepo's usual `IO0006` on `Path`:
  - `42.Monorepo.Cli`, `42.Monorepo.Repo.Generator`;
  - `42.c0ded0c.Core`, `.MsBuild`, `.PlantUml`;
  - `42.Crumble.Runtime.Core`, `.SourceGenerator.Orleans`;
  - `42.Utils.Async`, `42.Platform.Storyteller.Backend.CosmosDb`.
- **Packs.** `dotnet pack` puts `LICENSE` and `THIRD-PARTY-NOTICES.md` in the packages. `npm pack --dry-run` puts `LICENSE` in the SDK tarball.
- **42for.net.** `npm ci` and `npm run build` succeed. The footer links `LICENSE` on the home page and on the platform overview. The modal works, as in section 5.
- **Not run:**
  - `mrepo info` stops in this environment before it reaches the changed code, because the shell has no console (`Console.BufferWidth`). The side-by-side run covers the relative paths.
  - `42.c0ded0c.Core` builds only in Debug, because `AllowUnsafeBlocks` is set for Debug alone. That is unrelated to this change, so the test pack used `-c Debug`.

### 8. Fixes from the review

The independent review confirmed these, and all were fixed in `2cd49ac03`:

- `src/Platform/Storyteller/Backend.CosmosDb/src/CosmosDefaultJsonSerializer.cs` is Microsoft's `CosmosJsonDotNetSerializer` (azure-cosmos-dotnet-v3, MIT), renamed and made public, without the binary encoding. The sweep had missed it. Only commented-out code uses it. It now has a doc comment with the attribution, a row in the notices and Microsoft's MIT text.
- The link pattern kept a closing `*` of Markdown emphasis (`**https://x.com/a/b**`) and ran through `|`. Both are back to the old behaviour.
- The mrepo `.editorconfig` template had no attribution.
- One of the two vendored icons is the Azure Functions logo, not the Microsoft logo.
- The libgit2 entry, the Lucide row, the gear icon, and the maintenance steps of `VENDORED.md` and `.packages/README.md`.

The review found the rest accurate:

- Every path in the notices exists.
- Every anchor resolves.
- All MIT texts match their upstreams.
- Every commit and version matches.
- All dependency claims hold.

### 9. Changes after the pull request was opened

These came after the CodeRabbit review and the owner's decisions, and change parts of sections 1, 4 and 6:

- **Two copyright holders** (`77df871db`, `a57a7895d`). `LICENSE` has a line for each: Ales Kobr and 42for Software AB. The rest is still GitHub's MIT template; GitHub's detector (licensee) strips every copyright line before it compares the text, so the file is still detected as MIT. The README's License section says which owner holds which part. The GitHub Action's `LICENSE`, the 42for.net footer, `THIRD-PARTY-NOTICES.md` and `CLAUDE.md` name both.
- **The Huddlestock logo is gone** (`e08bc07c0`). The "Proudly powering" section of the 42for.net home page is commented out, with `[company]` in place of the name, and `huddlestock_white.svg` is deleted with its row under Trademarks. The sponsor strip's CSS stays, with its Vue.js docs credit.
- **`MonoMeRoot`** (`8fb25ada4`). After the rebase on `main`, both files come from `$(MonoMeRoot)` like the package icon. A repository that imports the props for code of another owner or under another license sets `PackLicenseTextPath` and `PackThirdPartyNoticesPath`, which name the two packed files (default: `LICENSE` and `THIRD-PARTY-NOTICES.md` of mono.me), with `PackageLicenseExpression` and `Authors` (`docs/Monorepo/good-habits.md`).
- **CodeRabbit's review** (`3a72bf2d5`):
  - The PlantUML and JSON-e READMEs point to the root `LICENSE` and `THIRD-PARTY-NOTICES.md` instead of saying that the rest of the repository is under "its own MIT license".
  - The SDK's `prepack` runs `scripts/copy-license.mjs` only where it exists, so `npm pack` of an extracted package keeps its `LICENSE`.
  - The MIT notices of React, core-js and normalize.css inside the Swagger UI bundle are left out on purpose. The bundle holds many more libraries, and its own `*.js.LICENSE.txt` files are not in the DLL. The notices name Swagger UI and say that the bundle includes MIT libraries.
