# Live demo: the exhibition

The live demo of the 2S Platform is **the exhibition**: a real project on the hosted platform that anyone with an account can join. Step into Fourth Wall Software, a fictional software house whose customers include Acme Corp and Globex, and see how the platform keeps their CRM, HR, CAD and Social solutions configured.

You join as a **Reader**, so it's read-only: look at everything, and nothing you do there can break it. Joining is free, like the rest of the platform while we shape its pricing.

## Start at the playground

[**exhibition.2s.42for.net**](https://exhibition.2s.42for.net/) is the front door of the exhibition. The applications of Fourth Wall Software run there, and read their configuration from the platform.

- **Try the applications.** BoomDesk, LooneyCAD, ScorpioSlack and the others are open to everyone, without an account.
- **Play a scenario.** Each of the ten scenarios makes one small change, such as a new prefix for BoomDesk's tickets. Watch the applications follow, with nothing deployed. After a minute or so, the change is put back.

To start a scenario, you need an account and a place in the exhibition. The wizard on the first page takes you through both. One scenario plays at a time, and every visitor sees it.

The applications sleep between visits, so the first answer can take about 15 seconds. The scenarios change only a view of their own, `stage`. The project described below, in the view `default`, stays as it is.

## Get in

The wizard of the playground joins you to the exhibition. You can also join in the admin UI:

1. Open [app.2s.42for.net](https://app.2s.42for.net) and sign up.
2. The onboarding walks you through a few steps. At the step **Exhibition**, check **Show me the exhibition**.
3. In the last step, create your own organization as well, or choose **Continue with the exhibition only** to look around first. You can create an organization later with **New organization** on Organizations.

![The onboarding step Exhibition: Join the exhibition, with the box Show me the exhibition](./images/exhibition-join.png)

Already have an account? **Organizations** ends with the card **The exhibition**: **Join the exhibition** opens it. Done looking? **Leave project** on the project's **Settings** takes it off your list, and the card brings it back whenever you want. The [admin UI page](admin-ui#signing-in-and-the-first-project) has the details.

## What you will find

Fourth Wall Software builds four solutions, CRM, HR, CAD and Social, as six branded applications for two customers:

- **Acme Corp:** cartoon physics, chaotic inventions and rocket-powered everything. Its IT department was flattened by an anvil it had ordered from itself.
- **Globex Corporation:** the friendliest employer in Cypress Creek, with hammocks for everyone, generous relocation packages and a doomsday device in the basement.

The project names the [annotation types](annotations) in its own words, with its own colors and icons, as any project can:

| The project calls it | The annotation | In the story |
| --- | --- | --- |
| Company | subject | Acme Corp and Globex |
| Department | context | five departments, such as Rocket-Powered Skates & Uncontrolled Propulsion |
| Solution | responsibility | CRM, HR, CAD and Social |
| Application | usage | a solution as one company knows it: BoomDesk, LooneyCAD, ScorpioSlack, … |
| AppUsage | execution | an application in one department |
| Job | unit | two background jobs, such as the CasualFridayEnforcer |
| JobInstance | unit of execution | a job running for one department |

In numbers: 30 annotations, 30 configurations, 11 schemas, 3 templates and 20 key/value pairs.

![The annotation tree of the exhibition as a Reader sees it: Acme Corp with its departments, applications and app usages](./images/exhibition-tree.png)

## Things to try

The addresses work once you have joined.

- **The tree and the graph.** Switch [Annotations](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/annotations?mode=tree) to the tree, **By subject** for the companies or **By responsibility** for the solutions, then open the [Graph](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/graph) to see what ties everything together.
- **The gravity paradox.** Acme turns gravity to `optional` for the whole company, and LooneyCAD turns it off. Yet LooneyCAD in Anvil Logistics gets `optional` back. The composition of [`exe.acme.cad.anvil-logistics`](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/configurations/exe.acme.cad.anvil-logistics/effective?show=composition) shows why, value by value.
- **A countdown that never ends.** The resolved configuration of [`exe.globex.social.doomsday-ux`](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/configurations/exe.globex.social.doomsday-ux/resolved) is computed on every read, so the East Coast takeover is always seven days away.
- **A rule instead of a value.** In the resolved configuration of [`exe.acme.crm.rocket-skates`](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/configurations/exe.acme.crm.rocket-skates/resolved), a JSON Logic rule sets the priority to `critical`, because the department's skates top out at 1200 km/h.
- **One template, two companies.** [Modeling → Templates](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/modeling/templates) has templates that fill in toon safety for Acme and lair compliance for Globex, and nothing for the other company.
- **Labels across types.** Filter the annotations with [`label:schema-validated`](https://app.2s.42for.net/fourth-wall/toons-and-tyrants/default/annotations?q=label:schema-validated) and get applications, app usages and a job instance of both companies in one list.

![The graph of the exhibition in the radial layout: Acme Corp on the left, Globex on the right, colored by the project's types](./images/exhibition-graph.png)

## What a Reader doesn't see

- **Secret values.** A secret stays a binding: Globex's escrow PIN shows as `@secret(globex.lairforce.escrowPin)`, and the public key/value pairs show their values.
- **People and machines.** You see no members, invitations or machines of the project, and no audit of its secrets.
- **Changes.** The screens are read-only for your role, so you change nothing.

The owner of the exhibition sees every visitor in its member list, with the name and the user name, which is usually the email. Nobody else does.

## Next

- Ready for your own? Create an organization with **New organization** on Organizations, or right in the onboarding.
- Want a service to read its configuration? The [quick start](documentation/quick-start) of the developer guide takes five steps.
- Curious what comes next? The [road map](road-map) has it.
