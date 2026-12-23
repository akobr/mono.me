# Self-hosting

The 2S Platform is open source. You can run your own copy in your own Azure subscription, with your own rules, and nobody else has access to it. This page helps you decide whether that's worth it for you, and says what to expect: **it is the real thing, but it isn't a packaged product.** There is no installer. You get the source, the templates we deploy our own platform with, and a runbook.

## In short

<div class="tip custom-block" style="padding-top: 8px">

- **What you get:** the same API, MCP server, admin UI and `sform` as on the hosted platform, under the [MIT License](https://github.com/akobr/mono.me/blob/main/LICENSE).
- **Where it runs:** on Microsoft Azure. It needs Azure Functions, Cosmos DB, Storage and Key Vault, so it doesn't run in another cloud or on your own servers.
- **Who can sign in:** you choose the identity provider, and that choice decides which tools you have. **The admin UI works only with WorkOS AuthKit.**
- **What it takes:** somebody who knows Azure, a number of steps by hand, and the will to keep it up to date.
- **What it costs:** about 4 to 7 US dollars a month for Azure at low use.

</div>

Just curious? [Try it on your computer first](#try-it-on-your-computer-first).

## Hosted or your own?

| | [Hosted platform](cloud) | Your own deployment |
| --- | --- | --- |
| **Start** | Sign up and go | Deploy it from the source |
| **Where the data is** | Azure in Sweden | The Azure region you choose |
| **Who can reach the data** | You, and we as the operator | Only you |
| **Sign-in** | WorkOS AuthKit (USA) | WorkOS AuthKit, Microsoft Entra ID or Keycloak |
| **Machines** | API keys and federated tokens | The same, and certificates (mTLS) after some setup |
| **AI assistants** | We decide which apps may write | You decide |
| **Updates, backups, monitoring** | We do them | You do them |
| **Agreements** | Our [license and data processing agreements](https://42for.software/legal/) | None with us, only the MIT License |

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
| **Invitation emails** | Yes | You send the link | You send the link |
| **[Recent sign-in](security#a-recent-sign-in-for-what-matters-most) for secrets** | On | Off, until you turn it on | Off, until you turn it on |
| **In our templates** | Ready | You edit two files | You edit two files |

Machines don't depend on this choice: API keys and federated tokens work with all three.

::: warning Choose once
An account belongs to the provider that created it. If you switch the provider later, nobody gets back to their old account, and nothing moves the accounts over.
:::

How to set up each one: [Selecting the provider](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md#selecting-the-provider).

## What you need

- **An Azure subscription** in which you are Owner, and the role Application Administrator in its Entra tenant.
- **A domain** for the addresses of the API, the admin UI and the MCP server.
- **On your computer:** the Azure CLI 2.71 or newer with Bicep, PowerShell 7.4 or newer, the .NET 10 SDK and Node.js.
- **An account** at the identity provider you chose. Error reports (Sentry) and analytics (PostHog) are optional: without a key of your own for them, your API and your admin UI send nothing.

## The way there

The [runbook of our production](https://github.com/akobr/mono.me/blob/main/docs/Platform/Deployment/runbook-azure-production.md) has every step in 13 phases, with a check after each. In short:

1. **Fork the repository** and write your own parameter file: the region, the names and the domains. Ours holds our own values, so don't use it as it is.
2. **Deploy the Azure resources** with the [Bicep templates](https://github.com/akobr/mono.me/tree/main/src/Platform/Deployment). On the very first run, set `cosmosTotalThroughputLimit = -1`, and put the limit back after step 5.
3. **Set up the identity provider** and the Entra applications, and run the templates again with their ids.
4. **Point your domain** to the API, the admin UI and the MCP server.
5. **Publish the API**, create the database with the tool `2sInitDb`, and publish the admin UI.
6. **Check it:** sign in, create a project, read a configuration with a machine.

Before others use it, change two things that still speak about us:

- **The onboarding.** Its texts on hosting, sub-processors and security describe *our* platform. They are in one file, [`onboarding.ts`](https://github.com/akobr/mono.me/blob/main/src/Platform/ui.admin/src/app/utils/onboarding.ts).
- **The reports of `sform`.** By default it sends usage data and error reports to us, also when it works with your platform. [Your platform can turn that off](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/own-configuration.md#the-clients) for everybody, or each person with `DO_NOT_TRACK=1`.

::: warning Two choices can't be undone
Azure sets the **free tier** of Cosmos DB only when the account is created, and only once per subscription. And the vault's **purge protection** can't be turned off: a deleted key stays for 90 days before it is gone.
:::

## What you look after

- **Updates.** There are no release packages yet. You build a newer commit and deploy it, and sometimes run `2sInitDb` again.
- **Backups.** The templates set up a continuous backup of the database for 7 days, in the same region. Anything longer is up to you, and so is trying a restore.
- **The vault.** It holds the keys to all secrets. If you lose the keys, you lose the secrets.
- **Who can get in.** Anybody who can sign in to your deployment can create an organization in it. So limit who can sign in, at your identity provider.
- **Monitoring.** The templates collect logs and warn you about costs. A check from outside that the API answers is yours to add.

## What it costs

We estimate **about 4 to 7 US dollars a month** for one environment at low use, most of it for an MCP server that is always on. If the MCP server may sleep, it is 0 to 2 dollars. This counts on Azure's free allowances. A bigger database, a second region or keys in security hardware cost more. The [cookbook](https://github.com/akobr/mono.me/blob/main/docs/Platform/Deployment/cookbook-azure-production.md#18-costs-to-expect) has the details.

## The limits today

- **No admin UI without WorkOS AuthKit**, and with Keycloak no `sform` for people either. There, people work through the API or an AI assistant.
- **One region.** The templates have no second region and no standby.
- **No private network.** The API, the database and the vault can be reached from the internet, protected by their sign-in.
- **Certificates for machines are off** in the templates. Turning them on takes a change of the Function App's settings, too, so read [the requirements](https://github.com/akobr/mono.me/blob/main/docs/Platform/Storyteller/authentication.md) first: a wrong setting would let somebody pretend to hold a certificate.
- **You may be the first.** We know of nobody who runs their own deployment yet. Expect rough edges, and please tell us about them.

## Support and license

- **The license is MIT.** Use it, change it, run it in your company, at no charge. It comes as it is, without a warranty.
- **We don't promise support** for your own deployment. Questions and bugs are welcome as [issues on GitHub](https://github.com/akobr/mono.me/issues), and we answer as our time allows. For a security problem, please [write to us instead](security#report-a-vulnerability).
- **Would you like us to run one for you?** We can talk about a dedicated deployment with your own identity provider: [hello@42for.software](mailto:hello@42for.software).

## Try it on your computer first

The whole platform starts with one command, with the database, the storage and the vault as emulators. It needs the .NET 10 SDK, Node.js 22.18 or newer, Docker and the Azure Functions Core Tools:

```bash
git clone https://github.com/akobr/mono.me.git
cd mono.me
dotnet run --project src/Platform/Aspire.Host/src
```

On the first start, run the resource `db-creator` once from the dashboard that opens; it creates the database. Then the admin UI is at `http://localhost:5173` and the API at `http://localhost:7071/api`. [Local development](https://github.com/akobr/mono.me/blob/main/docs/Platform/Aspire.Host/local-development.md) says what to set up first.

::: danger Only for trying out
This build doesn't check who may do what, so never open it to a network, and never put real secrets into it. With the settings of the repository, it also sends its error reports and the admin UI's analytics to us.
:::

## Next

- [Cloud hosting](cloud) — what we take care of on the hosted platform
- [Security](security) — how the platform protects secrets and access
- [Development guide on GitHub](https://github.com/akobr/mono.me/blob/main/docs/Platform/development.md) — how the source is built and tested
