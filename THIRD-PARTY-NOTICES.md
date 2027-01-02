# Third-party notices

The code of this repository is under the MIT License in [`LICENSE`](LICENSE) (Copyright (c) 2021-2026 Ales Kobr). The parts listed here come from others. They keep their own licenses, and `LICENSE` does not cover them. Every NuGet package of the repository carries this file next to `LICENSE`.

Each entry names the paths, the upstream, what was changed, and the license with its copyright line. The full texts of the MIT licenses are in [License texts](#license-texts); the other licenses are kept next to the parts they cover.

## Code and content from others

| Part | Paths | Upstream | License |
|---|---|---|---|
| JsonE.Net 3.0.1 | `src/Platform/Storyteller/Binding.JsonE/src` (with a metering patch, see its `VENDORED.md`) and `src/Platform/Storyteller/Binding.JsonE/test/Specification/more-tests.yml` (unchanged) | [json-everything](https://github.com/json-everything/json-everything) at `8b8ab34` | MIT, Copyright (c) .NET Foundation and Contributors; [text](#json-everything), also in `Binding.JsonE/src/LICENSE` |
| JSON-e specification suite | `src/Platform/Storyteller/Binding.JsonE/test/Specification/specification.yml` (unchanged) | [json-e](https://github.com/json-e/json-e) at `6d7b7af` | MPL-2.0; text in `Binding.JsonE/test/Specification/LICENSE-json-e.txt` |
| PlantUML class diagram generator 1.2.3 | `src/c0ded0c/PlantUml/src/Library` (namespace changed, batch generation added) | [pierre3/PlantUmlClassDiagramGenerator](https://github.com/pierre3/PlantUmlClassDiagramGenerator) at `126e745` | MIT, Copyright (c) 2015-2020 pierre3; [text](#plantumlclassdiagramgenerator), also in that folder's `LICENSE` |
| Grassfed.MurmurHash3 | `src/c0ded0c/Core/src/Hashing/MurmurHash3.cs` (made into a streaming hasher) | [judwhite/Grassfed.MurmurHash3](https://github.com/judwhite/Grassfed.MurmurHash3), a C# port of [MurmurHash3](https://github.com/aappleby/smhasher) by Austin Appleby (public domain) | MIT, Copyright (c) 2017 Jud White; [text](#grassfedmurmurhash3) |
| MurmurHash.Net | `src/Crumble/SourceGenerator.Shared/src/MurmurHash3.cs` (`Hash32` as a static class, with its own default seed, reading a block through an array) | [odinmillion/MurmurHash.Net](https://github.com/odinmillion/MurmurHash.Net) | MIT, Copyright (c) 2019 Evgeny Yuryev; [text](#murmurhashnet) |
| Cosmos DB serializer on JSON.NET | `src/Platform/Storyteller/Backend.CosmosDb/src/CosmosDefaultJsonSerializer.cs` (`CosmosJsonDotNetSerializer` renamed, public, without the binary encoding) | [Azure/azure-cosmos-dotnet-v3](https://github.com/Azure/azure-cosmos-dotnet-v3), `Microsoft.Azure.Cosmos/src/Serializer/CosmosJsonDotNetSerializer.cs` | MIT, Copyright (c) Microsoft Corporation; [text](#azure-cosmos-db-net-sdk) |
| Azure Functions OpenAPI extension, a custom build | `.packages/Microsoft.Azure.Functions.Worker.Extensions.OpenApi.2.0.0-preview-prop-naming.nupkg`, `.packages/Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.2.0.0-preview-prop-naming.nupkg` (binaries; see `.packages/README.md`) | [Azure/azure-functions-openapi-extension](https://github.com/Azure/azure-functions-openapi-extension), pull request #646 at `f49d978` | MIT, Copyright (c) Microsoft Corporation; [text](#azure-functions-openapi-extension) |
| Swagger UI 3.44.0 | Embedded in `Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.dll` of the package above | [swagger-api/swagger-ui](https://github.com/swagger-api/swagger-ui) | Apache-2.0, Copyright 2020 SmartBear Software Inc.; text in `.packages/swagger-ui-LICENSE.txt`. Its bundle includes MIT-licensed libraries such as React, core-js and normalize.css. |
| The sponsor strip of the Vue.js docs | `docs/42for.net/.vitepress/theme/_42styles.css` (`#special-sponsor`) and its markup in `_42Layout.vue` | [vuejs/docs](https://github.com/vuejs/docs), home page (2024) | MIT, Copyright (c) 2019 vuejs; [text](#vuejs-docs) |
| Analyzer rules of ASP.NET Core | `.editorconfig` (the `dotnet_diagnostic` rules of `[*.{cs,vb}]` and `[**/{test,samples,perf}/**.{cs,vb}]`) and the mrepo template `src/Monorepo/Cli/src/Templates/DotEditorConfigT4.tt` (with its generated `.cs`) | [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore), `.editorconfig` | MIT, Copyright (c) .NET Foundation and Contributors; [text](#aspnet-core) |
| Aspire service defaults template | `src/Platform/Aspire.ServiceDefaults/src/Extensions.cs`, `src/Crumble/Playground/Aspire.ServiceDefaults/src/Extensions.cs` | [dotnet/aspire](https://github.com/dotnet/aspire), template `aspire-servicedefaults` | MIT, Copyright (c) .NET Foundation and Contributors; [text](#aspire) |
| Visual Studio `.gitignore` | `.gitignore` and the mrepo templates `DotGitIgnoreT4.tt` (with their generated `.cs`) in `src/Monorepo/Cli/src/Templates` and `src/Monorepo/Repo.Generator/src/Templates` | [github/gitignore](https://github.com/github/gitignore), `VisualStudio.gitignore` | [CC0-1.0](https://creativecommons.org/publicdomain/zero/1.0/) (no notice required) |
| W3.CSS "Cafe" template | `src/Crumble/Playground/Development/src/wwwroot/index.html` (adapted) | [W3Schools templates](https://www.w3schools.com/w3css/w3css_templates.asp) | The W3Schools template terms: "You are free to modify, save, share, and use them in all your projects." The page loads W3.CSS and the Inconsolata font (OFL-1.1) from their hosts. |
| Inter and JetBrains Mono fonts | `docs/2s.42for.net/site/fonts` (Latin subsets) | [rsms/inter](https://github.com/rsms/inter), [JetBrains/JetBrainsMono](https://github.com/JetBrains/JetBrainsMono) | OFL-1.1, Copyright 2016 The Inter Project Authors, Copyright 2020 The JetBrains Mono Project Authors; texts in `Inter-LICENSE.txt` and `JetBrainsMono-LICENSE.txt` in that folder |

## Data and test material

| Part | Paths | Source | License |
|---|---|---|---|
| Time zone ids | `src/Platform/Storyteller/conformance/project-settings.json` (`timeZones`) and the catalogs generated from it | [tz database](https://www.iana.org/time-zones) 2026f, through NodaTime | Public domain |
| Color values of the Tailwind CSS palette | `src/Platform/ui.admin/src/app/utils/type-appearance.ts`, `src/Platform/ui.admin/src/app/assets/css/main.css`, `src/Platform/Cli/src/Output/TypeColors.cs`, `docs/2s.42for.net/site/styles.css` | [tailwindlabs/tailwindcss](https://github.com/tailwindlabs/tailwindcss) | MIT, Copyright (c) Tailwind Labs, Inc.; [text](#tailwind-css) |
| Icon names of Lucide | `src/Platform/Storyteller/conformance/project-settings.json` (`icons`) and the catalogs generated from it | [Lucide](https://lucide.dev); only the names are held, the icons come from the npm package `@iconify-json/lucide` at build time | ISC, Copyright (c) Lucide Icons and Contributors (the icon set; no icon is held here) |
| Example keys of RFC 7515 (Appendix A.3) and RFC 7517 (Appendix A.1) | Test JWKs in `src/Platform/Storyteller/Backend.Core/test/FederationValidationTests.cs`, `src/Platform/Storyteller/Api.Functions/test/FederationHttpTests.cs`, `src/Platform/Storyteller/Access.Certificates/testint/FederationPersistenceTests.cs` | [RFC 7515](https://www.rfc-editor.org/rfc/rfc7515), [RFC 7517](https://www.rfc-editor.org/rfc/rfc7517) | Public example key values from documents of the IETF Trust |

## Unknown origin

- `src/Crumble/Playground/Development/src/wwwroot/gear-icon.png`, the favicon of the Crumble playground's local page. Nothing in the file or its history names its source, so `LICENSE` does not claim it.

## Credits

- `src/Libraries/Utils/Async/src/AsyncLazy.cs` follows the idiom of Stephen Toub's post [AsyncLazy&lt;T&gt;](https://devblogs.microsoft.com/pfxteam/asynclazyt/).

## Trademarks

Names and logos of others belong to their owners and are not under the MIT License of this repository. Among them:

- The Microsoft logo (`icon.png` of the `OpenApi.Core` package in `.packages`), the Azure Functions logo (`icon.png` of the `Worker.Extensions.OpenApi` package), and the names of Microsoft products such as .NET, Azure and Visual Studio.
- Tetris, a trademark of The Tetris Company. Cetris (`src/Games/Cetris`) is a game for the command line in the style of Tetris, not affiliated with The Tetris Company.

## Dependencies

The packages that NuGet and npm restore are not held in the repository. Each comes under its own license, which its package states. A few have terms worth knowing before you build, run or ship the code:

- **FluentAssertions** is pinned to `[7.2.2]` (Apache-2.0) in `Directory.Packages.props`; 8.x is under the Xceed Community License, which is paid for commercial use. Tests only.
- **TickerQ** and its packages are pinned to `[10.4.0]` (MIT or Apache-2.0) in `Directory.Packages.props`, for the runtime of Crumble in `src/Crumble/Runtime.TickerQ`. From 10.5.0 on they are under a commercial license: a build needs a license certificate, and the software must not be part of a development framework that is given to others. An application that raises the version needs a license of its own.
- **JsonLogic, JsonPatch.Net and Json.More.Net** (json-everything) are MIT as source, but their NuGet binaries carry the Open Source Maintenance Fee EULA (`OSMFEULA.txt` in each package), which asks a fee of organizations above a revenue threshold. JsonPatch.Net reaches the Storyteller API and DbCreator, JsonLogic the configuration bindings. For JsonE.Net, the repository builds the MIT source instead (`Binding.JsonE`).
- **Microsoft.VisualStudio.Azure.Containers.Tools.Targets** (both Storyteller API projects, build time) and **Microsoft.Testing.Extensions.CodeCoverage** (through TUnit, in the automation tests) are under Microsoft's license terms.
- **QuikGraph** and **QuikGraph.Serialization** (MS-PL) and **LibGit2Sharp** (MIT) with its native libgit2 (GPL-2.0 with the linking exception; the code it bundles, such as zlib, PCRE2, llhttp and the winhttp definitions under the LGPL-2.1, keeps its own notices in `libgit2.license.txt`) are used by `src/Monorepo/Repo.Generator`.
- **axe-core** and **@axe-core/playwright** (MPL-2.0) run in the admin UI's end-to-end tests; **lightningcss** (MPL-2.0) is a build-time tool of Tailwind CSS and Vite.
- The admin UI bundles the **Fontsource** packages of Inter and JetBrains Mono (OFL-1.1).
- The builds of `sform` that need no .NET (`src/Platform/Cli/standalone`) hold their NuGet packages (MIT, Apache-2.0 and BSD-3-Clause) and the .NET runtime (MIT). Each archive and npm package brings their notices: `THIRD-PARTY-PACKAGES.txt`, which the build writes, and the folder `dotnet`.
- **NBuilder** 6.1.0 is listed in `Directory.Packages.props`, but no project references it. Its package metadata still points to the LGPL; its repository has been MIT since 2016.

## License texts

### json-everything

For JsonE.Net and the extra JSON-e cases.

```text
MIT License

Copyright (c) .NET Foundation and Contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### PlantUmlClassDiagramGenerator

For the PlantUML class diagram generator.

```text
The MIT License (MIT)

Copyright (c) 2015-2020 pierre3

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Grassfed.MurmurHash3

For the streaming MurmurHash3 of c0ded0c.

```text
MIT License

Copyright (c) 2017 Jud White

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### MurmurHash.Net

For the MurmurHash3 of Crumble.

```text
MIT License

Copyright (c) 2019 Evgeny Yuryev

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Azure Cosmos DB .NET SDK

For the Cosmos DB serializer of the Storyteller backend.

```text
MIT License

Copyright (c) Microsoft Corporation. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE
```

### Azure Functions OpenAPI extension

For the vendored packages in `.packages`.

```text
MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE
```

### Vue.js docs

For the sponsor strip of 42for.net (vuejs/docs as of 2024; the repository later moved to CC BY 4.0).

```text
MIT License

Copyright (c) 2019 vuejs

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### ASP.NET Core

For the analyzer rules of `.editorconfig` and of the mrepo template.

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Aspire

For the service defaults template.

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Tailwind CSS

For the color values of its palette.

```text
MIT License

Copyright (c) Tailwind Labs, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
