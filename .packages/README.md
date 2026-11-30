# Vendored packages

NuGet packages that no public feed has, kept in the repository so a clean machine, CI and a container restore them.
`nuget.config` lists this folder as the source `Vendored packages`; `.gitignore` keeps its `*.nupkg` files.

| Package | Version | SHA-256 of the file |
|---|---|---|
| `Microsoft.Azure.Functions.Worker.Extensions.OpenApi` | `2.0.0-preview-prop-naming` | `ea283bccda17cc99e96e4f898383256ad3b98f53700f7e655408d1f9aca04ca3` |
| `Microsoft.Azure.WebJobs.Extensions.OpenApi.Core` | `2.0.0-preview-prop-naming` | `689c4671dc0ea9faae6f5cebc89f3f1fb6d6f381de3d20a5e720572e6eca08cb` |

Both are a custom build (MIT, like the upstream project) of the naming-strategy change of the open pull request
[Azure/azure-functions-openapi-extension#646](https://github.com/Azure/azure-functions-openapi-extension/pull/646), at
commit `f49d978243f9e2312ce4fc55eb6ab472dae92bb7` (the `repository` of their nuspec). The Storyteller API needs it for
`OpenApiConfigurationOptions.NamingStrategy` (`src/Platform/Storyteller/Api.Functions/src/OpenApi/OpenApiConfigurationOptions.cs`);
the public `2.0.0-preview1` and `2.0.0-preview2`, which NuGet sorts above this version, do not have it. The files are the
ones the local builds restored until now (the global packages folder, whose content hashes they match). The worker
package's nuspec depends on the public `OpenApi.Core` `1.0.0`, so the Storyteller API, the Scheduler and the Supervisor
each reference `OpenApi.Core` themselves, and `Directory.Packages.props` pins both packages to the custom build.

`SHA256SUMS` holds the same hashes; the API's unit test workflow checks the files against it (`sha256sum -c SHA256SUMS`) before
anything is restored, and `nuget.config` maps the two ids to this folder only (`packageSourceMapping`). Remove a package, its row, its line of `SHA256SUMS` and, with the last one, the source in `nuget.config` once a public build has the change and
none of the three projects needs the custom version any more.

## Licenses

These packages are not covered by the repository's `LICENSE`; they keep the licenses of their upstreams
(`THIRD-PARTY-NOTICES.md` at the root has the full texts):

- Both packages: MIT, Copyright (c) Microsoft Corporation (the license of Azure/azure-functions-openapi-extension, also
  the `license` expression of their nuspecs). Their `icon.png` files are Microsoft trademarks: the Microsoft logo (`OpenApi.Core`) and the Azure Functions logo (`Worker.Extensions.OpenApi`).
- `Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.dll` embeds Swagger UI 3.44.0 as resources (`swagger-ui-bundle.js`,
  `swagger-ui-standalone-preset.js`, `swagger-ui.css`, `oauth2-redirect.html`): Apache-2.0, Copyright 2020 SmartBear
  Software Inc.; its license as published at `v3.44.0` is in `swagger-ui-LICENSE.txt`. The bundle includes MIT-licensed
  libraries such as React, core-js and normalize.css. Remove `swagger-ui-LICENSE.txt` with the Core package, and with a package also its rows in `THIRD-PARTY-NOTICES.md`.
