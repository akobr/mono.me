# Plans and Features of an Organization

Not every organization can use every feature of the platform. Three questions decide it, in this order:

| | Question | Who decides | Refusal |
| --- | --- | --- | --- |
| 1 | Does the **deployment** offer the feature? | The operator, in the app settings and, while the API runs, in the platform | `409 FeatureNotOffered` |
| 2 | Does the **plan** of the organization, or an add-on, include it? | The operator, with two configurations of `42dotnet.main` | `409 FeatureNotInPlan` |
| 3 | Does the **project** allow it? | An Administrator of the project | `400 MachineAccessNotSupported`, `409 ProtectionNotAllowed` |

A feature works only when all three say yes. A plan never gives what the deployment doesn't offer, and a project never gets more than the plan of its organization.

This page is about the second question. The first one is described in [Kinds a deployment turns off](authentication.md#machine-authentication-policy), [Levels a deployment turns off](key-values.md#levels-a-deployment-turns-off) and [What the platform turns off](own-configuration.md#what-the-platform-turns-off), and the third one in the [machine authentication policy](authentication.md#machine-authentication-policy) and the [policy for key/value pairs](key-values.md#project-policy).

Plans are off by default, and on the hosted platform too. Then every organization has every feature that its deployment offers, and the API looks nothing up. The design and its decisions are in [Features by Deployment, Plan and Project](specs/2026-12-27%20Features%20by%20Deployment,%20Plan%20and%20Project.md) (424-458).

## The features

| Feature | What it opens | A plan decides it |
| --- | --- | --- |
| `ApiKeys` | Machines with an API key | No, every plan has it |
| `ClientCredentials` | Machines with client credentials of the identity provider | No, only the deployment does |
| `FederatedMachines` | Machines that sign in with a token of the service they run in | Yes |
| `Certificates` | Machines with a certificate, with or without an API key, and shared certificates | Yes |
| `Hsm`, `Byok`, `Hyok` | Secrets of that [protection level](key-values.md#protection-levels) | Yes |
| `ExternalStores`, `Sso` | Nothing yet: no deployment offers them. A plan can already name them | Yes |

Public pairs and secrets of the level `Standard` belong to every plan, so they are no feature.

The names never change. They are stored in the definitions, in the plans of the organizations, and in the last known plan of each one.

## Settings

The section `Plans` of the app settings. The API reads it at the start only, and wrong settings stop the start. They never come from the platform, where a writer of the API's own configuration could turn the plans off for everybody.

| Setting | Environment variable | Default | Meaning |
| --- | --- | --- | --- |
| `Plans:Enabled` | `Plans__Enabled` | `false` | Whether the plans decide |
| `Plans:IntroducedAt` | `Plans__IntroducedAt` | none | From when on they decide. Needed while the plans are on: a date and time in ISO 8601 **with a time zone**, such as `2027-02-01T00:00:00Z` |
| `Plans:GraceDays` | `Plans__GraceDays` | `60` | How many days existing machines go on after their feature ended, 0 to 3650 |
| `Plans:Project` | `Plans__Project` | `42dotnet.main` | The project that holds the definitions and the plans of the organizations |
| `Plans:View` | `Plans__View` | `default` | The view of that project |

Don't move `Plans:IntroducedAt` while the plans are on and it has passed. The [60 days](#the-60-days) of many machines start there. After a pause, set a new date, so that the machines get their 60 days.

`main.bicep` has the parameters `plansEnabled`, `plansIntroducedAt` and `plansGraceDays`. The steps for production are in the runbook: [Turning the plans on](../Deployment/runbook-azure-production.md#turning-the-plans-on).

## The definitions

The plans that exist are the member `Plans` of the configuration of `rst.storyteller`, one object per plan, by its name:

```json
{
  "Plans": {
    "CommercialFree": {
      "Title": "Free",
      "OrganizationType": "Commercial",
      "IsFree": true,
      "Features": {}
    },
    "CommercialBusiness": {
      "Title": "Business",
      "OrganizationType": "Commercial",
      "Features": { "FederatedMachines": "Included", "Certificates": "Included", "Byok": "Included", "Hyok": "Included", "Hsm": "AddOn" }
    }
  }
}
```

| Member | Meaning |
| --- | --- |
| `Title` | The name people see. Without it, the name of the plan |
| `OrganizationType` | Required: `Personal` or `Commercial`. A plan is only for organizations of [its type](access.md#the-type-of-an-organization) |
| `IsFree` | `true` for the plan that an organization of this type has without an assigned one. At most one per type |
| `Features` | What the plan has, by the name of the feature: `Included`, or `AddOn` for one that can be added. Leave out what it doesn't have |

- **A mistake makes all definitions unusable**, because a wrong one would take features away from everybody on that plan: no `Plans`, a type that doesn't exist, a value other than `Included` and `AddOn`, the same plan, member or feature twice, or two free plans of a type. The API then uses the [last known plan](#when-the-plan-cant-be-read) of each organization and logs an error that names the mistake.
- **A feature this API doesn't know** is ignored with a warning, so the definitions may be ahead of a deployment.
- **Without a free plan of a type**, the built-in one applies: `FederatedMachines` for a personal organization, nothing for a commercial one.
- The names of members, plans and features ignore case. A write merges by the exact name, though: `ExpiresAt` and `expiresAt` are then two members of the document, which is a mistake like the others. Keep to the spelling that is there. The values `Included`, `AddOn`, `Personal` and `Commercial` don't.

### The five plans

The data set [`plans`](data-sets.md#plans) of DbCreator holds these:

| Plan | Title | Type | Included | Can be added |
| --- | --- | --- | --- | --- |
| `PersonalFree` | Free | Personal, free | `FederatedMachines` | |
| `PersonalPlus` | Plus | Personal | `FederatedMachines`, `Certificates`, `Byok` | `ExternalStores` |
| `CommercialFree` | Free | Commercial, free | | |
| `CommercialStarter` | Starter | Commercial | `FederatedMachines` | |
| `CommercialBusiness` | Business | Commercial | `FederatedMachines`, `Certificates`, `Byok`, `Hyok` | `Hsm`, `Sso`, `ExternalStores` |

```sh
2sInitDb seed plans                          # only when rst.storyteller has no configuration yet
sform account set -p 42dotnet.main -v default
sform story config edit rst.storyteller      # change the definitions later
```

The seed never changes a configuration that exists. When `rst.storyteller` has one already, merge the file of the set into it:

```sh
sform story config set rst.storyteller -i src/Platform/Storyteller/DbCreator/src/data-sets/plans/configurations/rst.storyteller.conf.json
```

One more plan, such as one for a single large customer, is one more member of `Plans`.

## The plan of an organization

What the operator assigned to an organization is the member `Subscription` of the configuration of `usg.<organization>.storyteller`:

```json
{
  "Subscription": {
    "Plan": "CommercialBusiness",
    "ExpiresAt": "2027-12-31T00:00:00Z",
    "AddOns": { "Hsm": { "ExpiresAt": "2027-03-01T00:00:00Z" } }
  }
}
```

| Member | Meaning |
| --- | --- |
| `Plan` | The name of a plan. Without it, the free plan of the type, with the add-ons on top |
| `ExpiresAt` | When the plan ends. Without it, never |
| `AddOns` | The added features by name, each an object with an `ExpiresAt`, or `{}` for one without an end |

- **An add-on counts with any plan**, also with one that doesn't list the feature. The `AddOn` of a definition only says what is on offer. So a trial is an add-on that ends soon.
- **A feature that is in the plan and added** ends at the later of the two ends.
- **An add-on this API doesn't know** is ignored with a warning. Any other mistake, such as a date that is none or a member that is there twice, makes the document unusable, and the [last known plan](#when-the-plan-cant-be-read) decides.
- **A time without a time zone** is UTC in the document. Write the `Z` anyway: `sform` reads a date of `-x` without one in the time zone of your computer.
- Only the document of the annotation itself counts, never what it inherits. The same holds for the definitions.

### Assigning a plan

With `sform`, as a Contributor of `42dotnet.main`. Whoever can write there decides every plan, so keep the members of that project to the operators. There is no command of its own for it: the versions of the configuration say who assigned what, and when.

```sh
sform account set -p 42dotnet.main -v default

# a plan with an end
sform story config set usg.acme.storyteller -x "Subscription.Plan=CommercialBusiness" -x "Subscription.ExpiresAt=2027-12-31T00:00:00Z"

# a trial: one feature until the end of February, whatever the plan
sform story config set usg.acme.storyteller -x "Subscription.AddOns.Hsm.ExpiresAt=2027-03-01T00:00:00Z"

# take something away again, such as the end of the plan or an add-on
sform story config edit usg.acme.storyteller
```

An Administrator of the organization sees the result with `sform account points get -p acme`.

- **Create the organization first.** A document that is older than the organization doesn't count (see [What decides](#what-decides)).
- `config set` merges into what is stored, so the second command keeps the plan. To remove a member, use `config edit`.
- **To end a plan, remove `Subscription` with `config edit`**, or give it an `ExpiresAt`. Don't delete the configuration or the annotation: that leaves no time, so [the 60 days](#the-60-days) can start at the wrong moment.
- The paths of `-x` need a recent `sform` ([Write a configuration](../../42for.net/cli/sform.md#write-a-configuration)).
- The plan counts without the annotation `usg.acme.storyteller`. Create it too, with `sform story set usg.acme.storyteller`, and the organization shows up in the catalog of the operator. Don't delete it afterwards: the configuration of a deleted annotation doesn't count.
- **A new plan works at once** for everything new. Before the API refuses something new, it reads the plan again. Every other answer may be 60 seconds old, which is how long an instance keeps what it read. An `ExpiresAt` is exact to the moment.

## What decides

| What the API finds | What the organization has |
| --- | --- |
| An assigned plan of its type that hasn't ended | The plan and the add-ons |
| No document, or one without `Subscription` | The free plan of its type |
| A plan after its `ExpiresAt` | The free plan of its type, and the add-ons until their own end |
| A plan of the other type, because the organization was [switched](access.md#the-type-of-an-organization) | The same: the free plan of its type now, and the add-ons |
| A document that was last saved before the organization was created | The free plan of its type, without the add-ons. The document belongs to an earlier organization of that name, which was deleted |
| The configuration of a deleted annotation | The free plan of its type |
| A document that can't be read or has a mistake, or a plan that has no definition and hasn't ended | The last known plan, see below |

An organization that was created before the API kept the day of creation has none, so for it the check for an earlier organization is left out.

### When the plan can't be read

A failure of the database or a typo of the operator must not stop the machines of a customer. So the API keeps the **last known plan** of each organization on its access point: the name of the plan, its features with their ends, and which features ended when. It writes that only when something changed, and always before it creates a machine that needs a feature of the plan.

When one of the two documents can't be used:

- **With a last known plan**, that one decides, with the ends it had.
- **Without one**, everything new follows the free plan of the organization's type, and the existing machines go on.

An instance that can't read the organization itself goes on with what it knew of it. Only a new machine that needs a feature of the plan has to wait: when the last known plan can't be written, the API answers `409 Conflict`, and the request works again once the database does.

A plan that can't be read never stops anything else. The API logs the problem as an error once, and tries again every 10 seconds while requests come.

### The organization of the operator

`42dotnet`, the organization of `Plans:Project`, has every feature that the deployment offers. That is decided before anything is read: the machines and the people who repair the two documents work there, and the API reads its own configuration from there.

## New and existing

A plan decides what an organization can **start** to use. What it uses already goes on: secrets without an end, machines for 60 days.

| Without the feature in the plan | Answer |
| --- | --- |
| Create a machine of the kind, or issue a shared certificate | `409 FeatureNotInPlan` |
| Enable a kind that the project doesn't have yet | `409 FeatureNotInPlan` |
| Allow a level that the project doesn't have yet | `409 FeatureNotInPlan` |
| Write a new secret of the level, write a deleted one again, or change a secret to the level | `409 FeatureNotInPlan`. An import names each such item |
| Save a policy that has the kind or the level already, or turn one off | Works |
| Read, change, rotate, delete or restore an existing secret of the level | Works, without an end |
| Reset or delete a machine, revoke a shared certificate | Works |
| Sign in as an existing machine of the kind, or renew its certificate | Works for 60 days, then `403 FeatureNotInPlan` |
| Anything with an API key, client credentials, a public pair or a `Standard` secret | Works, no plan decides it |

### The 60 days

The existing machines of `FederatedMachines` and `Certificates` go on for `Plans:GraceDays` days after the feature ended, so nobody's service stops from one moment to the next. The days start at the latest of these moments:

- `Plans:IntroducedAt`, for an organization that never had the feature in a plan;
- the creation of the organization;
- the end of the plan or of the add-on that had the feature;
- when somebody took the feature away: the change of the definitions, of the organization's plan, or of [its type](access.md#the-type-of-an-organization). A document that was deleted doesn't say when, so the moment the API notices it counts.

When the API can't tell what an organization had before, such as the first time it looks, it takes the last change of the definitions, the plan or the type. A document that was both saved and deleted before the API looked is no trace at all, so the days can then start earlier than the feature ended.

A plan that gets the feature back ends the countdown.

After the 60 days, each call of such a machine gets `403 FeatureNotInPlan` with the day in the message. The API checks the credentials first, so a stranger learns nothing about a plan. The [token endpoint](authentication.md#the-token-endpoint) doesn't mention plans: a federated machine still gets its token, and its calls get the `403`. The machines aren't deleted, and they work again as soon as the plan includes the feature.

Before `Plans:IntroducedAt`, nothing of this applies: nothing is refused and nothing is counted.

## Reading the features

`GET v1/access/points/{key}/features` says what an organization can use, before somebody runs into a refusal. The key is the organization or one of its projects (`acme` or `acme.billing`), and any role on that key is enough. Without one the answer is `403`, also when the organization doesn't exist. It is for people only: a machine gets `403` too.

```json
{
  "Organization": "acme",
  "Type": "Commercial",
  "Plan": { "State": "Current", "Name": "CommercialStarter", "Title": "Starter", "ExpiresAt": "2027-12-31T00:00:00+00:00" },
  "Features": [
    { "Name": "ApiKeys", "State": "Available", "IsAddOn": false },
    { "Name": "Certificates", "State": "NotInPlan", "IsAddOn": false, "WorksUntil": "2027-04-02T00:00:00+00:00" },
    { "Name": "Hsm", "State": "Available", "IsAddOn": true, "ExpiresAt": "2027-03-01T00:00:00+00:00" },
    { "Name": "Sso", "State": "NotOffered", "IsAddOn": false }
  ],
  "MachineCredentialKinds": [
    { "Name": "Certificate", "State": "NotInPlan", "IsAddOn": false, "WorksUntil": "2027-04-02T00:00:00+00:00" }
  ],
  "SecretProtections": [
    { "Name": "Byok", "State": "NotInPlan", "IsAddOn": false }
  ]
}
```

The example is shortened. `Features` lists all nine [features](#the-features). `MachineCredentialKinds` and `SecretProtections` say the same per kind of machine and per level of a secret, for a client that offers one of them to choose.

| `State` of a feature | Meaning |
| --- | --- |
| `Available` | It can be used, until `ExpiresAt` when it has an end. `IsAddOn` is `true` when it comes from an add-on |
| `NotOffered` | The deployment doesn't offer it: it is turned off, or the deployment lacks what it needs, such as a vault for the level |
| `NotInPlan` | The plan doesn't include it. `IsAddOn` is `true` when it can be added to the plan. `WorksUntil` says until when the existing machines work. Without it they go on, because the plan is unknown now. A level of a secret never has it |

| `State` of the plan | Meaning |
| --- | --- |
| `None` | No plan decides here: the plans are off or not introduced yet, or it is the organization of the operator |
| `Current` | The plan as it is assigned, or the free one |
| `LastKnown` | The plan can't be read now, so the last known one decides |
| `Unknown` | Neither is known: everything new follows the free plan, and what exists goes on |

- **What an available kind or level still needs** is a setting of the project: `GET …/machine-authentication` and `GET …/key-values/policy`.
- **For clients.** The names and states are texts, and a later version may add some: treat an unknown one as saying nothing. An API from before this feature answers `404`: then disable nothing, and show the refusal when it comes.

`sform account points get`, the admin UI and the MCP tool `get_organization_features` show this answer.

## The two codes

| `ErrorCode` | Status | Meaning | What helps |
| --- | --- | --- | --- |
| `FeatureNotOffered` | `409` | The deployment doesn't offer it. It says nothing about the organization | Another kind or level, or the operator of the deployment |
| `FeatureNotInPlan` | `409` | Something new needs a feature that the plan of the organization doesn't include | A plan that includes it, or an add-on |
| `FeatureNotInPlan` | `403` | An existing machine, more than 60 days after its feature ended. Its credentials are right, so new ones don't help | The same |

```json
{ "Message": "The plan of the organization 'acme' doesn't include the protection level 'Byok' (Byok).", "ErrorCode": "FeatureNotInPlan" }
```

For something new, the deployment is asked first and the project last. So a new machine of a kind that the deployment turned off always gets `FeatureNotOffered`, and one of a kind that neither the plan nor the project has gets `FeatureNotInPlan`. A call of an existing machine asks the plan last: when the deployment or the project turned its kind off, or its organization or project is [deleted](access.md#deletion), the answer is `401`, whatever the plan says.

## The code

- `Backend.Core/src/Features/`: the features (`PlatformFeatures`), what the deployment offers (`IDeploymentAvailability`), the settings (`PlanOptions`), the definitions (`PlanCatalog`), the plan of an organization (`PlanSubscription`), the decision (`PlanEvaluation`), the last known plan (`OrganizationPlanRecord`), the service that everything asks (`IOrganizationPlans`, `OrganizationPlans`) and the refusals (`FeatureErrors`);
- `Backend.CosmosDb/src/Accessing/CosmosOrganizationPlanSource.cs`: reads the two documents and the access point, and writes the last known plan. It reads in process and not through the API: otherwise the sign-in of a machine would wait for another sign-in;
- `Api.Functions/src/V1/OrganizationsHttp.cs` with `Api.Functions/src/Features/`: the endpoint.
