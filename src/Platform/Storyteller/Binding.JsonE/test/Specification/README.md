# JSON-e specification suite

Both files are copied unchanged from their upstreams and keep their licenses (for the rest of the repository, see the root `LICENSE` and `THIRD-PARTY-NOTICES.md`, which lists the other parts from others too):

| File | Upstream | License |
|---|---|---|
| `specification.yml` | [json-e/json-e](https://github.com/json-e/json-e), `specification.yml` at commit `6d7b7afff5931ec9eb3869bee4ffe69c41c7c072` (the `ref-repos/json-e` submodule of json-everything at the commit below) | MPL-2.0, see `LICENSE-json-e.txt` |
| `more-tests.yml` | [json-everything/json-everything](https://github.com/json-everything/json-everything), `src/JsonE.Tests/Files/more-tests.yml` at commit `8b8ab34027de5ad9f4ed50808b8e4889ca69cf4d` | MIT, Copyright (c) .NET Foundation and Contributors, see `../../src/LICENSE`; its header comment is json-e's |

`SpecificationSuite.cs` loads both. When the vendored source is synced again (`../../src/VENDORED.md`, "Re-sync"), copy both files from the new commits and update them here.
