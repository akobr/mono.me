# Exhibition Playground

The exhibition is the live demo of the 2S Platform: the project `fourth-wall` / `toons-and-tyrants`, which anyone with an account joins as a Reader. This area makes it a playground. A SPA leads a visitor in, the four applications of Fourth Wall Software run on the configuration of the exhibition, and the Director plays scenarios that change a value on the stage and put it back.

```text
   visitor ──► SPA: wizard, applications, scenarios
                 │ sign in, join      │ read, try         │ start a run
                 ▼                    ▼                   ▼
               2S API ◄── read ── cad, crm, hr, social ──► Director ── write ──► 2S API
                                  machines, in the view "stage"
```

The applications read, and the Director writes, the view `stage` of the project. The view `default` stays what its seed holds.

## The parts

| Folder | Project | What it is |
| --- | --- | --- |
| `Shared/` | `42.Platform.Exhibition.Shared` | What all five services share: the service defaults, forwarded headers, CORS, the rate limit and the errors as `application/problem+json` |
| `Apps.Shared/` | `42.Platform.Exhibition.Apps.Shared` | What an application is built from: the tenants of a Solution, their resolved configurations read at two speeds, a visitor's session, the common endpoints |
| `Apps.Cad/` | `42.Platform.Exhibition.Apps.Cad` | LooneyCAD, port 5361: drops a part off a ledge |
| `Apps.Crm/` | `42.Platform.Exhibition.Apps.Crm` | BoomDesk and LairForce CRM, port 5362: files tickets |
| `Apps.Hr/` | `42.Platform.Exhibition.Apps.Hr` | ToonDayHR and HammockHR, port 5363: incidents and leave |
| `Apps.Social/` | `42.Platform.Exhibition.Apps.Social` | ScorpioSlack, port 5364: messages, GIFs and a poll |
| `Director/` | `42.Platform.Exhibition.Director` | The Director, port 5360: the catalog of scenarios (`src/Scenarios/`, with [its README](Director/src/Scenarios/README.md)), the stage and the runs |
| `Aspire.Host/` | `42.Platform.Exhibition.Aspire.Host` | The AppHost of local development: the five services and the SPA against a platform that runs apart |
| `ui/` | `@42for.net/2splatform.exhibition` | The SPA, port 5183: Vue 3 on the stack of the admin UI, with a mock mode ([its README](ui/README.md)) |

- **Layout.** Source in `<project>/src`, unit tests in `<project>/test`. No project is packable. Each service builds its container image with the SDK (`dotnet publish -t:PublishContainer`, `akobr/2s-exhibition-{name}`).
- **Settings** live under `Exhibition:` and `Director:`. They are unrelated to the API's own `Exhibition:Organization`, `Project` and `Owner`.
- **The platform** is reached as a machine: an application reads its Solution through `42.Platform.Storyteller.Hosting`, the Director writes through `42.Platform.Storyteller.Sdk.NSwag`. No service references the code of the API.

## Run it

Without any backend, the SPA with its mock:

```sh
cd src/Platform/Storyteller/sdk.typescript/src && npm run prepare:local
cd ../../../Exhibition/ui/src && npm run prepare:local
npm run dev:mock    # http://localhost:5184
```

With the local platform, after the setup of [local development](../../../docs/Platform/Exhibition/local-development.md#set-it-up-once) (the view `stage` seeded, five machines, their keys in the user secrets of the host):

```sh
dotnet run --project src/Platform/Aspire.Host/src               # the platform, first
dotnet run --project src/Platform/Exhibition/Aspire.Host/src    # the exhibition; then open http://localhost:5183
```

## Test it

```sh
dotnet test --project src/Platform/Exhibition/Shared/test
dotnet test --project src/Platform/Exhibition/Apps.Shared/test
dotnet test --project src/Platform/Exhibition/Apps.Cad/test
dotnet test --project src/Platform/Exhibition/Apps.Crm/test
dotnet test --project src/Platform/Exhibition/Apps.Hr/test
dotnet test --project src/Platform/Exhibition/Apps.Social/test
dotnet test --project src/Platform/Exhibition/Director/test

cd src/Platform/Exhibition/ui/src
npm run lint && npm run typecheck && npm test && npm run test:e2e
```

The tests need no platform, no Docker and no secret. The applications and the Director are tested against a fake Storyteller API over the files of the data set `exhibit`, and every scenario of the catalog is played. The fixtures of the SPA's mock (`ui/src/app/mock/fixtures/`) are the services' real answers, written by these tests with `EXHIBITION_WRITE_FIXTURES=1`: never edit them by hand.

## Documentation

| Document | Content |
| --- | --- |
| [The Exhibition Playground](../../../docs/Platform/Exhibition/exhibition.md) | The parts, their contracts and settings, and the decisions |
| [Scenarios](../../../docs/Platform/Exhibition/scenarios.md) | The catalog, and how to write a scenario |
| [Running the Exhibition Playground Locally](../../../docs/Platform/Exhibition/local-development.md) | The mock, the Aspire host and its setup, the tests, the fixtures, troubleshooting |
| [Runbook: Deploy the Exhibition Playground to Production](../../../docs/Platform/Deployment/runbook-exhibition.md) | The first deployment, its checks, the levers and the way back |
| [The spec](../../../docs/Platform/Exhibition/specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md) | The design |

The templates of the deployment are in [`src/Platform/Deployment`](../Deployment/README.md#the-exhibition-playground), and the workflow is `.github/workflows/Platform.Exhibition.yml`.
