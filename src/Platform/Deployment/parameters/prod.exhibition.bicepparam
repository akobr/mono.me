// The exhibition playground of production, deployed as prod-2sx-main to the subscription prod-42fornet-sub
// (docs/Platform/Deployment/runbook-exhibition.md). Every value is a literal here, including the ids that exist only
// after a later step: commit each as soon as it is known (none is a secret). exhibition.bicep owns the settings of the
// five services, so a run with an id left empty removes its settings. Only the owner's email comes from a variable
// (src/Platform/Deployment/README.md).

using '../exhibition.bicep'

param environment = 'prod'
param location = 'swedencentral'
// Only the Static Web App's metadata is there; the SPA is served from the global edge (prod.bicepparam).
param staticWebAppLocation = 'eastus2'
param regionCode = 'eusec'

param dnsZone = '42for.net'
param exhibitionHostName = 'exhibition.2s.42for.net'
param apiHostName = 'api.2s.42for.net'
param appHostName = 'app.2s.42for.net'

// The AuthKit values of prod.bicepparam: the Director validates a visitor's token as the API does, so the two files
// change together (runbook-azure-production.md, "Adding the custom AuthKit domain" and "Enabling Multiple Applications
// in WorkOS"). No custom AuthKit domain yet: the WorkOS API issues the user tokens, per client id, and the SPA keeps its
// session in localStorage. authKitAudience is the aud of the WorkOS JWT template, which main.bicep derives from its
// trust domain; authKitAudiences stays at its default [] until the platform's file lists the audiences.
param authKitDomain = 'palatial-omen-84.authkit.app'
param authKitCustomDomain = false
param authKitClientId = 'client_01M3MMVAP9HG798GFH9WS2NB8J'
param authKitAudience = 'https://2s.42for.net'

// The stage: the view of the exhibition's project that the applications read and the Director writes (runbook, step 1).
param stageOrganization = 'fourth-wall'
param stageProject = 'toons-and-tyrants'
param stageView = 'stage'

param ownerEmail = readEnvironmentVariable('PLATFORM_OWNER_EMAIL')

// The playground's own workspace takes little of the free 5 GB a month, which it shares with the platform's.
param logDailyCapGb = '0.05'

// The budget prod-2sx-budget of the resource group: 10 a month, so the first email comes at 5. Its first month is the
// month of the first run; if that is a later month, set its first day before the run, then never change it.
param exhibitionBudgetAmount = 10
param exhibitionBudgetStartDate = '2026-12-01'

// Step 2: the application id of "2S Platform Machine Federation" (New-MachineFederationApplication.ps1).
param storytellerAudienceAppId = '8e6538ee-d6cf-49f6-9663-efbcebd0b12f'

// Step 3: the images of the first build of Platform.Exhibition.yml, ghcr.io/akobr/2s-exhibition-<service>:<commit>.
// Only the run that creates the apps reads them.
param directorInitialImage = 'ghcr.io/akobr/2s-exhibition-director:9d76c6546c26524b5380825883ea48ec0355fa13'
param cadInitialImage = 'ghcr.io/akobr/2s-exhibition-cad:9d76c6546c26524b5380825883ea48ec0355fa13'
param crmInitialImage = 'ghcr.io/akobr/2s-exhibition-crm:9d76c6546c26524b5380825883ea48ec0355fa13'
param hrInitialImage = 'ghcr.io/akobr/2s-exhibition-hr:9d76c6546c26524b5380825883ea48ec0355fa13'
param socialInitialImage = 'ghcr.io/akobr/2s-exhibition-social:9d76c6546c26524b5380825883ea48ec0355fa13'

// Step 4: the object id of the service principal of "2S Exhibition Deployment" (New-DeploymentApplication.ps1
// -DisplayName '2S Exhibition Deployment' -GitHubEnvironment prod.42.Platform.Exhibition).
param exhibitionDeploymentPrincipalId = '56061df6-3c39-4dc9-aa42-0f423d202ab1'

// Step 6: the ids of the five machines of fourth-wall.toons-and-tyrants, as sform account machine create prints them.
// Empty until then: the services start without the platform.
param directorMachineId = '6f6881e4-7b0d-4306-bdd9-2b7c5657ca9c'
param cadMachineId = 'b48484e5-be3a-474d-893a-d99f6fb3988e'
param crmMachineId = '516d1f95-df07-4742-a752-219b9a24ce40'
param hrMachineId = '9d906f89-66c2-4b2d-99c6-4c7847f3f824'
param socialMachineId = '154903f0-8a5c-4fa3-9c07-698006a764ec'

// Step 7: true once the five Container Apps exist, so that later runs keep the images that Platform.Exhibition.yml
// deployed. false only for the run that creates them (step 5).
param appsExist = true

// Step 8: true once the CNAME of exhibition.2s.42for.net resolves.
param bindCustomDomain = true

// The Director scales to zero between visits, like the applications. 1 keeps it up: no cold start before a scenario,
// for about 6 USD a month at the idle rate, since the MCP server already uses the free grant (runbook, "The levers").
param directorMinReplicas = 0
