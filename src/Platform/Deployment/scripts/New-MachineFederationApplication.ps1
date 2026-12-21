#Requires -Version 7.4
<#
.SYNOPSIS
    The audience of machines that sign in with an Azure managed identity, "2S Platform Machine Federation".

.DESCRIPTION
    Finds or creates the single-tenant application (no secret, no certificate, no redirect URI), its service principal,
    and its App ID URI api://<application id>. It stands for the Storyteller API as the audience of managed identity
    tokens and nothing else: a workload asks its managed identity for a token for api://<application id>
    (STORYTELLER_MANAGED_IDENTITY_RESOURCE) and exchanges it at the token endpoint of its project for a Storyteller
    token of its Federated machine (docs/Platform/Storyteller/authentication.md, "Azure managed identity"). The first
    workloads are the five services of the exhibition playground (docs/Platform/Deployment/runbook-exhibition.md), and
    the API itself, which reads its own configuration as a Federated machine on prod-2s-api-mi
    (docs/Platform/Deployment/runbook-azure-production.md, "The API's own configuration").

    The tokens are v1 (api.requestedAccessTokenVersion unset), as those of "2S Platform Token Exchange". So a project
    whose machines use them needs:

    - a trusted issuer with the issuer https://sts.windows.net/<tenant id>/ : the tenant's id (a GUID, never a domain)
      and the trailing slash, compared exactly; its keys from discovery; a maximum token lifetime of 86700 seconds,
      which covers the token's exp - iat: the managed identity endpoint caches a token for about 24 hours, and Entra
      dates iat five minutes back. The API takes up to 90000 (step 6 of the runbook);
    - per machine, a federation rule with the audience api://<application id> and, as the subject, the object
      (principal) id of the managed identity, never its client id. A wildcard is refused for this issuer.

    With v2 tokens the issuer would be https://login.microsoftonline.com/<tenant id>/v2.0 and the audience the bare
    application id. The script stops if the application asks for v2 tokens, or if it has another App ID URI, rather
    than change either: the rules of the machines pin the pair.

    Every identity of the tenant can get a token for the audience; the subject of a machine's rule is what picks its
    identity. With -IdentityName, once the identities exist, the application also accepts only them: each gets the
    application's default app role, and the service principal requires an assignment (appRoleAssignmentRequired), so
    Entra issues no token for the audience to any other identity of the tenant. This is defense in depth. The
    assignments come first, so no service is locked out. From then on a new or re-created identity gets no token
    until the script runs again for it.

    Run it as an Application Administrator of the tenant. Then put the printed application id into
    storytellerAudienceAppId of parameters/prod.exhibition.bicepparam and ownConfigurationAppId of
    parameters/prod.bicepparam and commit it. Safe to run again; a run with -IdentityName only adds assignments, so run it
    once per resource group (the playground's identities live in prod-2sx-eusec-rg, the API's in prod-2s-eusec-rg).

.EXAMPLE
    $federation = ./scripts/New-MachineFederationApplication.ps1
    $federation.ClientId   # storytellerAudienceAppId of parameters/prod.exhibition.bicepparam
    $federation.Issuer     # --issuer of sform account machine issuer set
    $federation.Audience   # --audience of sform account machine create

.EXAMPLE
    ./scripts/New-MachineFederationApplication.ps1 -IdentityName prod-2sx-director-mi, prod-2sx-cad-mi, prod-2sx-crm-mi, prod-2sx-hr-mi, prod-2sx-social-mi

.EXAMPLE
    ./scripts/New-MachineFederationApplication.ps1 -IdentityName prod-2s-api-mi -ResourceGroup prod-2s-eusec-rg
#>
[CmdletBinding()]
param(
    [string] $DisplayName = '2S Platform Machine Federation',

    [Parameter(HelpMessage = 'The managed identities of the workloads, once they exist: only they may then get tokens for the application.')]
    [string[]] $IdentityName = @(),

    [Parameter(HelpMessage = 'The resource group of the identities of -IdentityName.')]
    [string] $ResourceGroup = 'prod-2sx-eusec-rg'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Import-Module (Join-Path $PSScriptRoot 'EntraApplications.psm1') -Force

$tenantId = az account show --query tenantId -o tsv
$appId = Get-OrCreateApplication -DisplayName $DisplayName -SignInAudience AzureADMyOrg
$principalId = Get-OrCreateServicePrincipal -AppId $appId

# The App ID URI that a managed identity token for the application carries as aud (v1 tokens): api://<application id>,
# which Entra allows without a verified domain.
$identifierUri = "api://$appId"
$app = az ad app show --id $appId --query '{uris:identifierUris, version:api.requestedAccessTokenVersion}' -o json | ConvertFrom-Json
$uris = @($app.uris | Where-Object { $_ })

if ($uris -cnotcontains $identifierUri) {
    if ($uris.Count -gt 0) {
        throw "Application '$DisplayName' has the App ID URI(s) $($uris -join ', '), not $identifierUri. The rules of the machines pin the audience: fix it by hand, or remove the other URI(s) first."
    }

    az ad app update --id $appId --identifier-uris $identifierUri --output none
    Write-Host "App ID URI of '$DisplayName' set: $identifierUri"
}
else {
    Write-Host "App ID URI of '$DisplayName' is $identifierUri."
}

if ($null -ne $app.version -and [int] $app.version -ne 1) {
    throw "Application '$DisplayName' asks for v$($app.version) access tokens (api.requestedAccessTokenVersion). The runbook's trusted issuer and rules are the v1 pair: the issuer https://sts.windows.net/<tenant>/ with the App ID URI as aud. Set it back to null (the manifest) and run the script again."
}

# The v1 issuer of the tenant, with its trailing slash: the trusted issuer of a project compares it exactly.
$issuer = "https://sts.windows.net/$tenantId/"

if ($IdentityName.Count -gt 0) {
    $graphBase = 'https://graph.microsoft.com/v1.0'

    foreach ($name in $IdentityName) {
        $identityPrincipalId = az identity show --resource-group $ResourceGroup --name $name --query principalId -o tsv

        # The default app role (an empty GUID): an assignment without a role, which needs no role on the application.
        $assigned = @(az rest --method GET --url "$graphBase/servicePrincipals/$principalId/appRoleAssignedTo" --query "value[?principalId=='$identityPrincipalId'].id" -o json | ConvertFrom-Json)
        if ($assigned.Count -gt 0) {
            Write-Host "The identity $name ($identityPrincipalId) is already assigned to '$DisplayName'."
            continue
        }

        $file = New-TemporaryFile
        try {
            [ordered]@{
                principalId = $identityPrincipalId
                resourceId  = $principalId
                appRoleId   = '00000000-0000-0000-0000-000000000000'
            } | ConvertTo-Json | Set-Content -Path $file.FullName -Encoding utf8NoBOM
            az rest --method POST --url "$graphBase/servicePrincipals/$principalId/appRoleAssignedTo" --headers 'Content-Type=application/json' --body "@$($file.FullName)" --output none
        }
        finally {
            Remove-Item -Path $file.FullName -Force
        }

        Write-Host "The identity $name ($identityPrincipalId) is assigned to '$DisplayName'."
    }

    # Only after every assignment: an identity without one gets no token from this moment on.
    $required = az ad sp show --id $appId --query appRoleAssignmentRequired -o tsv
    if ($required -ne 'true') {
        az ad sp update --id $appId --set appRoleAssignmentRequired=true --output none
        Write-Host "'$DisplayName' now requires an assignment: no other identity of the tenant gets a token for it."
    }
    else {
        Write-Host "'$DisplayName' requires an assignment."
    }
}
else {
    Write-Host "Put storytellerAudienceAppId = '$appId' into parameters/prod.exhibition.bicepparam and ownConfigurationAppId = '$appId' into parameters/prod.bicepparam, and commit them."
    Write-Host "The trusted issuer of the project: the issuer $issuer (discovery), a maximum token lifetime of 86700 seconds (--max-lifetime 86700, step 6 of the runbook)."
    Write-Host "The rule of each machine: the audience $identifierUri, the subject the object (principal) id of its managed identity."

    if ((az ad sp show --id $appId --query appRoleAssignmentRequired -o tsv) -eq 'true') {
        Write-Warning "'$DisplayName' requires an assignment: only assigned identities get tokens for it. Run the script with -IdentityName for a new or re-created identity."
    }
}

[pscustomobject]@{
    ClientId      = $appId
    IdentifierUri = $identifierUri
    PrincipalId   = $principalId
    TenantId      = $tenantId
    Issuer        = $issuer
    Audience      = $identifierUri
}
