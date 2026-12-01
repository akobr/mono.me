#Requires -Version 7.4
<#
.SYNOPSIS
    The exhibition playground, step 9: the GitHub environment of its deployment workflow.

.DESCRIPTION
    Creates or updates the environment prod.42.Platform.Exhibition (a required reviewer, deployments from the branch
    main only) and sets its variables from the outputs of the deployment of exhibition.bicep (prod-2sx-main). The one
    secret, AZURE_STATIC_WEB_APPS_API_TOKEN, goes from the Static Web App to GitHub without being printed.

    The variables are what Platform.Exhibition.yml reads:

    - AZURE_CLIENT_ID, AZURE_TENANT_ID, AZURE_SUBSCRIPTION_ID, AZURE_RESOURCE_GROUP: the sign-in of the deployment
      identity "2S Exhibition Deployment" and the group of the five Container Apps;
    - AZURE_DIRECTOR_APP_NAME, AZURE_CAD_APP_NAME, AZURE_CRM_APP_NAME, AZURE_HR_APP_NAME, AZURE_SOCIAL_APP_NAME: the
      Container Apps that az containerapp update --image changes;
    - API_BASE_URL, ADMIN_URL, DIRECTOR_URL, APP_CAD_URL, APP_CRM_URL, APP_HR_URL, APP_SOCIAL_URL, AUTH_API_HOSTNAME,
      AUTH_LOCAL_STORAGE_SESSION, ENVIRONMENT_NAME: the SPA's app-config.json, by the names its deploy step takes.

    Needs the Azure CLI signed in to the subscription and the GitHub CLI signed in as an admin of the repository.
    Variables whose value is empty are left as they are. Safe to run again: run it again after a run of
    exhibition.bicep that changed an output, such as the AuthKit domain.

    The platform's deployment identity gets nothing here: this environment has its own application, and its
    federated credential names this environment only (New-DeploymentApplication.ps1 -GitHubEnvironment).

.EXAMPLE
    ./scripts/Set-ExhibitionGitHubEnvironment.ps1 -DeploymentClientId <appId of "2S Exhibition Deployment">
#>
[CmdletBinding()]
param(
    [string] $Repository = 'akobr/mono.me',
    # The GitHub environment: <environment>.42.<area dotted path> (decisions, "GitHub environments").
    [string] $Environment = 'prod.42.Platform.Exhibition',

    [Parameter(HelpMessage = 'environmentName of the SPA''s app-config.json, not the GitHub environment.')]
    [string] $EnvironmentName = 'production',

    [string] $Subscription = 'prod-42fornet-sub',

    [Parameter(HelpMessage = 'The name of the subscription deployment of exhibition.bicep, whose outputs are read.')]
    [string] $DeploymentName = 'prod-2sx-main',

    [Parameter(Mandatory, HelpMessage = 'The application id of "2S Exhibition Deployment" (New-DeploymentApplication.ps1).')]
    [string] $DeploymentClientId,

    [Parameter(HelpMessage = 'The GitHub login of the required reviewer; the signed-in user by default.')]
    [string] $Reviewer = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# PowerShell 7.4+: a native command (az, gh) that exits with a nonzero code throws, so the script stops there.
$PSNativeCommandUseErrorActionPreference = $true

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

# The five services of the output services, by name: the Container App and its URL.
$services = Get-Output 'services'
function Get-ExhibitionService([string] $Name) {
    $service = $services.PSObject.Properties[$Name]
    if ($null -eq $service) {
        throw "The deployment $DeploymentName has no service '$Name' in its output services."
    }

    return $service.Value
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
Set-GitHubVariable 'AZURE_DIRECTOR_APP_NAME' (Get-ExhibitionService 'director').appName
Set-GitHubVariable 'AZURE_CAD_APP_NAME' (Get-ExhibitionService 'cad').appName
Set-GitHubVariable 'AZURE_CRM_APP_NAME' (Get-ExhibitionService 'crm').appName
Set-GitHubVariable 'AZURE_HR_APP_NAME' (Get-ExhibitionService 'hr').appName
Set-GitHubVariable 'AZURE_SOCIAL_APP_NAME' (Get-ExhibitionService 'social').appName
Set-GitHubVariable 'API_BASE_URL' (Get-Output 'apiBaseUrl')
Set-GitHubVariable 'ADMIN_URL' (Get-Output 'adminUrl')
Set-GitHubVariable 'DIRECTOR_URL' (Get-ExhibitionService 'director').url
Set-GitHubVariable 'APP_CAD_URL' (Get-ExhibitionService 'cad').url
Set-GitHubVariable 'APP_CRM_URL' (Get-ExhibitionService 'crm').url
Set-GitHubVariable 'APP_HR_URL' (Get-ExhibitionService 'hr').url
Set-GitHubVariable 'APP_SOCIAL_URL' (Get-ExhibitionService 'social').url
Set-GitHubVariable 'AUTH_API_HOSTNAME' (Get-Output 'authApiHostname')
Set-GitHubVariable 'AUTH_LOCAL_STORAGE_SESSION' ([string](Get-Output 'authLocalStorageSession')).ToLowerInvariant()
Set-GitHubVariable 'ENVIRONMENT_NAME' $EnvironmentName

# Without a custom AuthKit domain the host name is empty, and an empty value is never written. A value left from a
# custom domain would win over AUTH_LOCAL_STORAGE_SESSION in the SPA, so say how to remove it.
if ([string]::IsNullOrWhiteSpace((Get-Output 'authApiHostname'))) {
    Write-Host "  AUTH_API_HOSTNAME must not exist without a custom AuthKit domain. If the list shows one: gh variable delete AUTH_API_HOSTNAME --repo $Repository --env $Environment"
}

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
