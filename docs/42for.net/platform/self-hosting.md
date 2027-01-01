# Self-hosting

The 2S Platform is open source. You can run your own copy in your own Azure subscription, with your own rules, and we have no access to it. This page helps you decide whether that's worth it for you, and says what to expect: **it is the real thing, but it isn't a packaged product.** There is no installer. You get the source, the templates we deploy our own platform with, and a runbook.

## In short

<div class="tip custom-block" style="padding-top: 8px">

- **What you get:** the same API, MCP server, admin UI and `sform` as on the hosted platform, under the [MIT License](https://github.com/akobr/mono.me/blob/main/LICENSE).
- **Where it runs:** on Microsoft Azure. It needs Azure Functions, Cosmos DB, Storage and Key Vault, so it doesn't run in another cloud or on your own servers.
- **Who can sign in:** you choose the identity provider, and that choice decides which tools you have. **The admin UI works only with WorkOS AuthKit.**
- **What it takes:** somebody who knows Azure, a number of steps by hand, and the will to keep it up to date.
- **What it costs:** about 4 to 7 US dollars a month for Azure at low use. [A safer sign-in to the admin UI](#what-it-costs) costs more.

</div>

Just curious? [Try it on your computer first](#try-it-on-your-computer-first).

## Hosted or your own?

| | [Hosted platform](cloud) | Your own deployment |
| --- | --- | --- |
| **Start** | Sign up and go | Deploy it from the source |
| **Where the data is** | Azure in Sweden | The Azure region you choose |
| **Who can reach the data** | You, and we as the operator | You, not we |
| **Sign-in** | WorkOS AuthKit (USA) | WorkOS AuthKit, Microsoft Entra ID or Keycloak |
| **Machines** | API keys, federated tokens and certificates (mTLS) | The same, certificates after some setup. With WorkOS AuthKit also client credentials |
| **AI assistants** | We decide which apps may write | You decide |
| **Updates, backups, monitoring** | We do them | You do them |
| **Agreements** | Our [license and data processing agreements](https://42for.software/legal/) | None with us, only the MIT License |

In both cases the data is on Microsoft's servers. And if you sign people in with WorkOS AuthKit, [the risk that remains](security#the-risk-that-remains) is the same as on the hosted platform.

Your own deployment makes sense when a rule leaves you no choice: the data has to stay in your subscription, an identity provider in the USA is out of the question, or no one outside your company may have access. If it is only about the secrets, look at [holding the key yourself](security#secrets) first. That works on the hosted platform too.

## Choose the identity provider

A deployment has **one** provider for the sign-in of people. It decides what works:

| | WorkOS AuthKit | Microsoft Entra ID | Keycloak |
| --- | --- | --- | --- |
| **Runs** | In the USA | In your tenant | Where you host it |
| **The API** | Yes | Yes | Yes |
| **MCP server** | Yes | Yes | Yes |
| **Admin UI** | Yes | **No** | **No** |
| **`sform`, for people** | Yes | Yes | **No** |
| **Inviting people** | By email, once you add an API key of WorkOS | No emails. The person signs up with `sform`, then you give them a role with `sform` | No emails. The person signs up through the API, and you give them a role there |
| **[Recent sign-in](security#a-recent-sign-in-for-what-matters-most) for secrets** | On | Off. Add the claim `auth_time` to your access tokens before you turn it on, or nobody reaches a secret | Off, until you turn it on |
| **In our templates** | Ready | You change them | You change them |

Our templates set up WorkOS AuthKit only. For the other two you change `modules/functions.bicep`. If you want the MCP server too, also change `modules/mcp.bicep` and the check in `main.bicep` that asks for an AuthKit domain.

Machines don't depend on this choice: API keys and federated tokens work with all three.

::: warning Choose once
An account belongs to the provider that created it. If you switch the provider later, nobody gets back to their old account, and nothing moves the accounts over.
:::

How to set up each one: [Selecting the provider](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md#selecting-the-provider).

## What you need

- **An Azure subscription**, pay-as-you-go, in which you are Owner, and the role Application Administrator in its Entra tenant. It must not have a Cosmos DB account with the **free tier** yet: Azure gives one per subscription, and our templates ask for it.
- **A domain** for the addresses of the API, the admin UI and the MCP server.
- **On your computer:** the Azure CLI 2.71 or newer with Bicep, PowerShell 7.4 or newer, the .NET 10 SDK (10.0.401 or newer) and Node.js 24.
- **An account** at the identity provider you chose. Error reports (Sentry) and analytics (PostHog) are optional: without a key of your own for them, your API and your admin UI send nothing.

## The way there

The [runbook of our production](https://github.com/akobr/mono.me/blob/main/docs/Platform/Deployment/runbook-azure-production.md) takes you through the API, the database and the admin UI in 13 phases, with checks on the way. In short:

1. **Fork the repository** and write your own two parameter files, one for the resources and one for the domains: the region, the names and the domains. Ours hold our own values, so don't use them as they are. Set `product` as well as `company`, with the same values in both files: with the default, the Function App gets a name that is already ours.
2. **Deploy the Azure resources** with the [Bicep templates](https://github.com/akobr/mono.me/tree/main/src/Platform/Deployment). On the very first run, set `cosmosTotalThroughputLimit = -1`, and put the limit back after step 5.
3. **Set up the identity provider** and the Entra applications, and run the templates again with their ids.
4. **Point your domain** to the API and the admin UI.
5. **Publish the API**, create the database with the tool `2sInitDb`, and publish the admin UI.
6. **Check it:** sign in, create a project, read a configuration with a machine.
7. **Add the MCP server**, if you want AI assistants to use the platform. It is off in the templates, and it has [a runbook of its own](https://github.com/akobr/mono.me/blob/main/docs/Platform/Deployment/runbook-mcp-server.md).

Some files still point to us. Change them before others use your platform:

- **The onboarding.** Its texts on hosting, sub-processors and security describe *our* platform. They are in one file, [`onboarding.ts`](https://github.com/akobr/mono.me/blob/main/src/Platform/ui.admin/src/app/utils/onboarding.ts).
- **The settings of `sform`.** In its file [`app.config.json`](https://github.com/akobr/mono.me/blob/main/src/Platform/Cli/src/app.config.json), set `general.baseUrl` to the address of your API and delete the section `authentication`, which names our test sign-in. Then `sform` asks your API how to sign in.
- **The reports of `sform`.** By default it sends usage data and error reports to us, also when it works with your platform. The sure way to stop that for everybody is the same `app.config.json`: set `logging.sentryDsn` and `telemetry.postHogProjectToken` to `""` before you build your `sform`. Each person can also set `DO_NOT_TRACK=1`. [Your platform can turn the reports off](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/own-configuration.md#the-clients), too, but not for certain: while your API is still waking up, `sform` gets no answer and may report to us.
- **The reports of `2sInitDb`,** the tool of step 5. It sends its errors to us, too. To stop that, set `sentryDsn` to `""` in its [`app.config.json`](https://github.com/akobr/mono.me/blob/main/src/Platform/Storyteller/DbCreator/src/app.config.json) before you run it.

::: warning Two choices can't be undone
Azure sets the **free tier** of Cosmos DB only when the account is created. And the vault's **purge protection** can't be turned off: a deleted key stays for 90 days before it is gone.
:::

## What you look after

- **Updates.** There are no release packages yet. You build a newer commit and deploy it, and sometimes run `2sInitDb` again.
- **Backups.** The templates set up a continuous backup of the database for 7 days, in the same region. Anything longer is up to you, and so is trying a restore.
- **The vault.** It holds the keys to all secrets. If you lose the keys, you lose the secrets.
- **Who can get in.** Anybody who can sign in to your deployment can create an organization in it. So limit who can sign in, at your identity provider. With Microsoft Entra ID, register the application for your own tenant only (single tenant): the API itself doesn't check which tenant a person comes from.
- **Monitoring.** The templates collect logs and warn you about costs. A check from outside that the API answers is yours to add.

## What it costs

We estimate **about 4 to 7 US dollars a month for Azure** for one environment at low use, most of it for an MCP server that is always on. If the MCP server may sleep, it is 0 to 2 dollars. This counts on Azure's free allowances. A bigger database, a second region or keys in security hardware cost more. The [cookbook](https://github.com/akobr/mono.me/blob/main/docs/Platform/Deployment/cookbook-azure-production.md#18-costs-to-expect) has the details.

WorkOS AuthKit is free at this size. Two things cost extra there: a sign-in on your own domain, 99 US dollars a month, and a connection to your company's own sign-in (SSO), 125 US dollars a month for each. Without a domain of your own, the admin UI keeps the session in the storage of the browser, where a malicious script in the page could read it. We run without it today, too.

## The limits today

- **No admin UI without WorkOS AuthKit**, and with Keycloak no `sform` for people either. There, people work through the API. They sign up with one call of it, and after that an AI assistant can help, too. With our templates it only reads until you trust its app, and it gets no secrets.
- **One region.** The templates have no second region and no standby.
- **No private network.** The API, the database and the vault can be reached from the internet, protected by their sign-in.
- **Certificates for machines are off** in the templates. Turning them on takes a change of the Function App's settings, too, so read [the requirements](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md) first: a wrong setting would let somebody pretend to hold a certificate.
- **You may be the first.** We know of nobody who runs their own deployment yet. Expect rough edges, and please tell us about them.

## Support and license

- **The license is MIT.** Use it, change it, run it in your company, at no charge. It comes as it is, without a warranty.
- **We don't promise support** for your own deployment. Questions and bugs are welcome as [issues on GitHub](https://github.com/akobr/mono.me/issues), and we answer as our time allows. For a security problem, please [write to us instead](security#report-a-vulnerability).
- **Would you like us to run one for you?** We can talk about a dedicated deployment with your own identity provider: [hello@42for.software](mailto:hello@42for.software).

## Try it on your computer first

The whole platform runs on your computer, with the database, the storage and the vault as emulators. It needs the .NET 10 SDK (10.0.401 or newer), Node.js 22.18 or newer, Docker and the Azure Functions Core Tools 4:

```bash
git clone https://github.com/akobr/mono.me.git
cd mono.me

# once: without this value the API doesn't start. To try it out, any 64 hexadecimal digits will do
dotnet user-secrets set "Auth:TokenExchange:Actors:0:Authentication:ClientSecretHash" "0000000000000000000000000000000000000000000000000000000000000000" --project src/Platform/Storyteller/Api.Functions/src

dotnet run --project src/Platform/Aspire.Host/src
```

The last command prints a link to its dashboard; open it. On the first start, run the resource `db-creator` there once. It creates the database. Then the admin UI is at `http://localhost:5173` and the API at `http://localhost:7071/api`. [Running the platform locally](https://github.com/akobr/mono.me/blob/main/docs/Platform/development.md) says what to set up first.

::: danger Only for trying out
This build doesn't check who may do what, so never open it to a network, and never put real secrets into it. With the settings of the repository, you sign in at our test environment at WorkOS in the USA, which keeps your name and email address. The build also sends its error reports and the admin UI's analytics to us, and its onboarding shows our agreements.
:::

## Next

- [Cloud hosting](cloud) — what we take care of on the hosted platform
- [Security](security) — how the platform protects secrets and access
- [Running the platform locally, on GitHub](https://github.com/akobr/mono.me/blob/main/docs/Platform/development.md) — tools, settings, test data and troubleshooting
