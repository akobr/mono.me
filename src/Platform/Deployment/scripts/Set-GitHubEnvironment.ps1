#Requires -Version 7.4

<#
.SYNOPSIS
    Cookbook, step 15: the GitHub environment of the deployment workflows.

.DESCRIPTION
    Creates or updates the environment (a required reviewer, deployments from the branch main only) and sets its
    variables from the outputs of the deployment of main.bicep and the parameters. The one secret,
    AZURE_STATIC_WEB_APPS_API_TOKEN, goes from the Static Web App to GitHub without being printed.

    Needs the Azure CLI signed in to the environment's subscription and the GitHub CLI signed in as an admin of the
    repository. Variables whose value is empty are left as they are. Safe to run again.

    AZURE_MCP_APP_NAME, the Container App of the MCP server that Platform.Storyteller.Mcp.yml deploys, is -McpAppName or
    the output mcpAppName of the deployment, which is empty while mcpEnabled is false (runbook-mcp-server.md, phase 8).

    The check of the API's deployment (Platform.Storyteller.Api.Functions.yml, Test-ApiDeployment.ps1) reads a Standard
    secret through the smoke machine (runbook, phase 11.1): -SmokeKey sets STORYTELLER_SMOKE_KEY (the full key of its
    configuration, @{organization}.{project}.{view}.{annotation key}), -SmokeProperty STORYTELLER_SMOKE_PROPERTY (the
    property of the bound secret; the check takes secret when it is empty), and -SmokeApiKey the secret
    STORYTELLER_SMOKE_API_KEY (the machine's API key, written to gh through its standard input, never printed or passed
    as an argument). -SentryOrganization sets SENTRY_ORGANIZATION, the slug that links the build's Sentry release in the
    deployment's summary. Each is optional: without it, the variable or the secret is left as it is.

    -TelemetryOrigins sets VITE_TELEMETRY_ORIGINS: the origins the admin UI may also connect to, for the Sentry DSN and the
    PostHog host that the platform sets for it (Clients:AdminUi of the API) instead of -SentryDsn and -PostHog*. The
    platform's values count only while VITE_SENTRY_DSN and VITE_POSTHOG_* don't exist: delete them with gh variable delete,
    and pass -PostHogHost '', which has a default.

.EXAMPLE
    ./scripts/Set-GitHubEnvironment.ps1 -DeploymentClientId <appId> -BaseAccountId user_01... `
        -SentryDsn https://...@o0.ingest.de.sentry.io/0 -PostHogProjectToken phc_...

.EXAMPLE
    ./scripts/Set-GitHubEnvironment.ps1 -DeploymentClientId <appId> -BaseAccountId user_01... `
        -SmokeKey '@42dotnet.deploy-check.default.rst.storyteller-api' -SmokeApiKey (Read-Host -AsSecureString 'API key of the smoke machine') `
        -SentryOrganization 42fornet
#>
[CmdletBinding()]
param(
    [string] $Repository = 'akobr/mono.me',
    # The GitHub environment: <environment>.42.<area dotted path> (decisions, "GitHub environments").
    [string] $Environment = 'prod.42.Platform',

    [Parameter(HelpMessage = 'VITE_ENVIRONMENT_NAME of the admin UI (Sentry and PostHog environment), not the GitHub environment.')]
    [string] $EnvironmentName = 'production',

    [string] $Subscription = 'prod-42fornet-sub',

    [Parameter(HelpMessage = 'The name of the subscription deployment of main.bicep, whose outputs are read.')]
    [string] $DeploymentName = 'prod-2s-main',

    [Parameter(Mandatory)]
    [string] $DeploymentClientId,

    [Parameter(Mandatory)]
    [string] $BaseAccountId,

    [string] $SentryDsn = '',
    [string] $PostHogProjectToken = '',
    [string] $PostHogHost = 'https://eu.i.posthog.com',

    [Parameter(HelpMessage = 'VITE_TELEMETRY_ORIGINS: https origins of the telemetry settings that the platform sets for the admin UI.')]
    [ValidatePattern('^https://[^/\s?#@]+$')]
    [string[]] $TelemetryOrigins = @(),

    [Parameter(HelpMessage = 'AZURE_MCP_APP_NAME: the Container App of the MCP server; the output mcpAppName of the deployment by default.')]
    [string] $McpAppName = '',

    [Parameter(HelpMessage = 'The GitHub login of the required reviewer; the signed-in user by default.')]
    [string] $Reviewer = '',

    [Parameter(HelpMessage = 'STORYTELLER_SMOKE_KEY: the full key of the configuration the check of the API deployment reads, @{organization}.{project}.{view}.{annotation key}.')]
    [string] $SmokeKey = '',

    [Parameter(HelpMessage = 'STORYTELLER_SMOKE_PROPERTY: the property of the bound secret in that configuration; the check takes secret when it is empty.')]
    [string] $SmokeProperty = '',

    [Parameter(HelpMessage = 'The secret STORYTELLER_SMOKE_API_KEY: the API key of the smoke machine (Read-Host -AsSecureString).')]
    [securestring] $SmokeApiKey,

    [Parameter(HelpMessage = 'SENTRY_ORGANIZATION: the slug of the Sentry organization, for the release link in the summary of the API deployment.')]
    [string] $SentryOrganization = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# PowerShell 7.4+: a native command (az, gh) that exits with a nonzero code throws, so the script stops there.
$PSNativeCommandUseErrorActionPreference = $true

# Checked before anything changes.
Import-Module (Join-Path $PSScriptRoot 'ApiDeployment.psm1') -Force
if ($SmokeKey) {
    Assert-ApiSmokeSetting -SmokeKey $SmokeKey
}

if ($null -ne $SmokeApiKey -and $SmokeApiKey.Length -gt 0) {
    Assert-ApiSmokeSetting -SmokeApiKey $SmokeApiKey
}

if ($SentryOrganization -and $SentryOrganization -notmatch '^[A-Za-z0-9_-]+$') {
    throw "-SentryOrganization '$SentryOrganization' is not the slug of a Sentry organization (the part before .sentry.io)."
}

function Set-GitHubVariable([string] $Name, [string] $Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) {
        Write-Host "  $Name (empty, left as it is)"
        return
    }

    gh variable set $Name --repo $Repository --env $Environment --body $Value
    Write-Host "  $Name"
}

# Writes the value to the standard input of gh, without a trailing new line and without it ever being an argument.
function Set-GitHubSecret([string] $Name, [string] $Value) {
    $gh = (Get-Command gh -CommandType Application | Select-Object -First 1).Source
    $info = [System.Diagnostics.ProcessStartInfo]::new($gh)
    foreach ($argument in @('secret', 'set', $Name, '--repo', $Repository, '--env', $Environment)) {
        $info.ArgumentList.Add($argument)
    }

    $info.RedirectStandardInput = $true
    $info.UseShellExecute = $false
    $process = [System.Diagnostics.Process]::Start($info)
    $process.StandardInput.Write($Value)
    $process.StandardInput.Close()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "gh secret set $Name failed with exit code $($process.ExitCode)."
    }

    Write-Host "  $Name (secret)"
}

az account set --subscription $Subscription
$outputs = az deployment sub show --name $DeploymentName --query properties.outputs -o json | ConvertFrom-Json
function Get-Output([string] $Name) {
    return $outputs.$Name.value
}

# An output that a deployment of an older template doesn't have yet: empty then.
function Get-OptionalOutput([string] $Name) {
    $output = $outputs.PSObject.Properties[$Name]
    if ($null -eq $output) {
        return ''
    }

    return [string] $output.Value.value
}

if (-not $McpAppName) {
    $McpAppName = Get-OptionalOutput 'mcpAppName'
}

if (-not $Reviewer) {
    $Reviewer = gh api user --jq .login
}

$reviewerId = [int64](gh api "users/$Reviewer" --jq .id)

Write-Host "Environment '$Environment' of $Repository, required reviewer $Reviewer"
$environmentBody = @{
    reviewers                = @(@{ type = 'User'; id = $reviewerId })
    deployment_branch_policy = @{ protected_branches = $false; custom_branch_policies = $true }
} | ConvertTo-Json -Depth 5
$environmentBody | gh api --method PUT "repos/$Repository/environments/$Environment" --input - --silent

# Deployments from the branch main only: remove every other policy (a tag policy named main too), and add the branch
# policy main when it is missing.
$policiesPath = "repos/$Repository/environments/$Environment/deployment-branch-policies"
$policies = @(gh api $policiesPath --paginate --jq '.branch_policies[] | {id, name, type}' | ForEach-Object { $_ | ConvertFrom-Json })
foreach ($policy in $policies | Where-Object { -not ($_.name -ceq 'main' -and $_.type -ceq 'branch') }) {
    gh api --method DELETE "$policiesPath/$($policy.id)" --silent
    Write-Host "  removed the $($policy.type) policy '$($policy.name)'"
}

if (-not ($policies | Where-Object { $_.name -ceq 'main' -and $_.type -ceq 'branch' })) {
    gh api --method POST $policiesPath -f name=main -f type=branch --silent
}

Write-Host 'Variables:'
Set-GitHubVariable 'AZURE_CLIENT_ID' $DeploymentClientId
Set-GitHubVariable 'AZURE_TENANT_ID' (Get-Output 'tenantId')
Set-GitHubVariable 'AZURE_SUBSCRIPTION_ID' (Get-Output 'subscriptionId')
Set-GitHubVariable 'AZURE_RESOURCE_GROUP' (Get-Output 'resourceGroupName')
Set-GitHubVariable 'AZURE_FUNCTIONAPP_NAME' (Get-Output 'functionAppName')
Set-GitHubVariable 'AZURE_KEYVAULT_NAME' (Get-Output 'keyVaultName')
Set-GitHubVariable 'AZURE_MCP_APP_NAME' $McpAppName
Set-GitHubVariable 'STORYTELLER_BASE_ACCOUNT_ID' $BaseAccountId
Set-GitHubVariable 'VITE_API_BASE_URL' (Get-Output 'apiBaseUrl')
Set-GitHubVariable 'VITE_AUTH_API_HOSTNAME' (Get-Output 'authApiHostname')
Set-GitHubVariable 'VITE_AUTH_LOCAL_STORAGE_SESSION' ([string](Get-Output 'authLocalStorageSession')).ToLowerInvariant()
Set-GitHubVariable 'VITE_ENVIRONMENT_NAME' $EnvironmentName
Set-GitHubVariable 'VITE_SENTRY_DSN' $SentryDsn
Set-GitHubVariable 'VITE_POSTHOG_PROJECT_TOKEN' $PostHogProjectToken
Set-GitHubVariable 'VITE_POSTHOG_HOST' $PostHogHost
Set-GitHubVariable 'VITE_TELEMETRY_ORIGINS' ($TelemetryOrigins -join ' ')
Set-GitHubVariable 'STORYTELLER_SMOKE_KEY' $SmokeKey.Trim()
Set-GitHubVariable 'STORYTELLER_SMOKE_PROPERTY' $SmokeProperty
Set-GitHubVariable 'SENTRY_ORGANIZATION' $SentryOrganization

Write-Host 'Secrets:'
$token = az staticwebapp secrets list --resource-group (Get-Output 'resourceGroupName') --name (Get-Output 'staticWebAppName') --query properties.apiKey -o tsv
if ([string]::IsNullOrWhiteSpace($token)) {
    throw "The Static Web App $(Get-Output 'staticWebAppName') returned no deployment token."
}

try {
    Set-GitHubSecret 'AZURE_STATIC_WEB_APPS_API_TOKEN' $token
}
finally {
    Remove-Variable -Name token
}

if ($null -eq $SmokeApiKey -or $SmokeApiKey.Length -eq 0) {
    Write-Host '  STORYTELLER_SMOKE_API_KEY (not given, left as it is)'
}
else {
    # Plain text only for the standard input of gh, dropped right after.
    $smokeApiKeyText = [System.Net.NetworkCredential]::new('', $SmokeApiKey).Password
    try {
        Set-GitHubSecret 'STORYTELLER_SMOKE_API_KEY' $smokeApiKeyText
    }
    finally {
        $smokeApiKeyText = $null
        Remove-Variable -Name smokeApiKeyText
    }
}
