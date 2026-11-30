# Data set `exhibit-tse`: the view `tse` of the exhibit

The second view of the demo [`exhibit`](../exhibit/README.md): **Top Secret Experimentation and testing environments**, where Fourth Wall Software tries things out before Acme Corp and Globex get them. It holds only the Solutions CAD and Social, their Applications LooneyCAD (Acme Corp) and ScorpioSlack (Globex), and the two Companies above them, so the view stays small and its differences from `default` stand out in the admin UI's **Compare views** and **Compare with view**.

A data set seeds one view, so the view is a set of its own, with the target `fourth-wall` / `toons-and-tyrants` / `tse`. Seed `exhibit` first: this set adds the view to the project that `exhibit` makes, and leaves the project, its settings and the view `default` alone.

| Path | Content |
| --- | --- |
| `set.json` | the manifest: target `fourth-wall` / `toons-and-tyrants` / `tse`, with the view's description |
| `annotations/` | 6 annotations: `sbt.acme`, `sbt.globex`, `rst.cad`, `rst.social`, `usg.acme.cad`, `usg.globex.social` |
| `schemas/` | the 5 schemas that apply to them, as in `exhibit` |
| `templates/` | the Application template `usg`, as in `exhibit` (Globex's `lairCompliance`) |
| `configurations/` | 6 configurations |
| `key-values.json` | the 13 public pairs that these configurations bind, most with other values than in `default` |

## What differs from `default`

**Annotations** (what **Compare with view** shows on **Annotations**):

| Key | In `tse` |
| --- | --- |
| `sbt.acme`, `rst.social` | identical |
| `sbt.globex` | `doomsdayReadiness` `DEFCON 1` and `takeoverTarget` `West Coast (pilot)` in its values |
| `rst.cad` | the label `experimental`, and the value `labBudget` |
| `usg.acme.cad` | a longer description, the label `beta`, version `12.0.0-beta.3`, codename `Thinner Air` |
| `usg.globex.social` | the title "ScorpioSlack (Insider Preview)", the label `beta`, version `8.0.0-rc.1`, codename `Stinger Ray`, and an expiry on 31 March 2027 in `America/Chicago` |

**Configurations** (own documents; **Effective** adds what the inheritance changes, such as CAD's Moon gravity under LooneyCAD's `-9.81`, and a resolved read what the pairs change):

| Key | In `tse` |
| --- | --- |
| `sbt.acme`, `sbt.globex` | identical; only a resolved read differs, by the pairs they bind (the rocket mail, the lair, the demands, the takeover target) |
| `rst.cad` | support tier `bronze` and a looser SLA, all telemetry sampled, Moon gravity (`1.62`) in the simulation, fewer render samples and editors, the feature `experimental-physics` |
| `rst.social` | messages kept 7 days, GIFs up to `pg-13`, the channel `#lab-results`, the status `in-the-lab`, the feature `self-destructing-messages` |
| `usg.acme.cad` | gravity `-9.81` and `physics.gravity` `reversed`, the export format `holo-blueprint`, the part `antigravity-boots`, the feature `anti-gravity` |
| `usg.globex.social` | the channel `#tse-war-room`, other favourite GIFs, the reaction 🧪, and a countdown that is always 3 days away instead of 7 |

**Key/value pairs** (the store of the view; `tse` has only these 13, all `Public`):

| Key | `default` | `tse` |
| --- | --- | --- |
| `fourthwall.status.url` | `https://status.fourthwall.example` | `https://status-tse.fourthwall.example` |
| `fourthwall.support.email` | `help@fourthwall.example` | `lab@fourthwall.example` |
| `fourthwall.support.hours` | `24/7, except during plot twists` | `Whenever the experiment allows` |
| `fourthwall.telemetry.endpoint` | `https://telemetry.fourthwall.example/ingest` | `https://telemetry-tse.fourthwall.example/ingest` |
| `acme.delivery.rocketMail` | `https://rocketmail.acme.example/dispatch` | `https://rocketmail-tse.acme.example/dispatch` |
| `acme.looneycad.licenseServer` | `licenses.acme.example:27000` | `licenses-tse.acme.example:27001` |
| `acme.portal.host` | `portal.acme.example` | the same |
| `globex.lair.host` | `lair.globex.example` | `lair-tse.globex.example` |
| `globex.hammock.vendorsUrl` | `https://hammocks.cypresscreek.example/vendors` | the same |
| `globex.slack.workspace` | `scorpio.globex.example` | `scorpio-tse.globex.example` |
| `globex.slack.giphyRating` | `pg` | `pg-13` |
| `globex.takeover.target` | `East Coast` | `West Coast (pilot)` |
| `globex.un.demandsUrl` | `https://lair.globex.example/demands` | `https://lair-tse.globex.example/demands-draft` |

Every pair that the six configurations and the template bind is in the view, so a resolved read of the view binds them all; an interpolation (`@[...]`) without its pair would answer `422`.

## Seed

```sh
dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed exhibit
dotnet run --project src/Platform/Storyteller/DbCreator/src -- seed exhibit-tse
```

The two sets have different views, so they are seeded in two runs: one run has one target. `exhibit-tse` has no `Standard` pair and needs no vault. For a deployment's exhibition, give it the same `--organization`, `--project` and `--owner` as `exhibit`.

To import instead, into a project that has the view `tse` already:

```sh
sform account set -p fourth-wall.toons-and-tyrants -v tse
sform story kv import src/Platform/Storyteller/DbCreator/src/data-sets/exhibit-tse/key-values.json
sform story import src/Platform/Storyteller/DbCreator/src/data-sets/exhibit-tse
```

## Things to try

```sh
sform story config usg.acme.cad --resolved -v tse
sform story config usg.globex.social --resolved -v tse
sform story kv -v tse --values
```

In the admin UI: **Views** → **Compare** on the row of `tse`; or select the six keys on **Annotations** or **Configurations** of `default` and use **Compare with view** → `tse`.
