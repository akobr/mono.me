#Requires -Version 7.4
<#
.SYNOPSIS
    Load test (424-244), step 2: the Azure Load Testing resource prod-2s-api-lt and the roles of its identity.

.DESCRIPTION
    Checks that Azure Load Testing is offered in the location (Sweden Central by default; otherwise it stops with the
    offered locations, and you run it again with -Location northeurope and note it in the results), creates the
    resource by hand, not in main.bicep (it exists only for the credit period), with a system-assigned identity and
    the tags of the environment, and gives that identity:

    - Key Vault Secrets User on the two secrets loadtest-reader-key and loadtest-writer-key only (not the vault), so
      the tests read the machine keys as secret parameters. Initialize-LoadTestData.ps1 creates the secrets; when they
      don't exist yet, this part is skipped with a note, and a second run assigns them.
    - Monitoring Reader on the Function App, the Cosmos DB account and Application Insights only, which the server-side
      metrics of the reports need.

    Safe to run again: an existing resource and existing role assignments are kept. Remove-LoadTestResources.ps1 undoes
    all of it.

.EXAMPLE
    ./load-tests/scripts/New-LoadTestResource.ps1
    ./load-tests/scripts/New-LoadTestResource.ps1 -Location northeurope
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $Location = 'swedencentral'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Import-Module (Join-Path $PSScriptRoot 'LoadTest.Common.psm1') -Force
$names = Get-LoadTestName
$subscriptionId = Select-LoadTestSubscription

az extension add --name load --upgrade --only-show-errors --output none
az provider register --namespace Microsoft.LoadTestService --wait --output none

# The locations come as display names ("Sweden Central"); compare them as ARM names.
# The provider names the type 'loadtests' (JMESPath compares case-sensitively), so match it in PowerShell, ignoring case.
$offered = @((az provider show --namespace Microsoft.LoadTestService --query resourceTypes -o json | ConvertFrom-Json) |
    Where-Object { $_.resourceType -eq 'loadTests' } | ForEach-Object { $_.locations } |
    ForEach-Object { ($_ -replace '\s', '').ToLowerInvariant() })
if ($offered.Count -eq 0) {
    throw 'The provider Microsoft.LoadTestService lists no locations for loadtests; check az provider show --namespace Microsoft.LoadTestService.'
}
if ($offered -notcontains $Location.ToLowerInvariant()) {
    throw "Azure Load Testing is not offered in $Location. Offered: $($offered -join ', '). Run again with -Location northeurope (and note it in the results)."
}
Write-Host "Azure Load Testing is offered in $Location."

$resourceId = Get-LoadTestResourceId -SubscriptionId $subscriptionId -Kind LoadTest
$existing = az resource list --resource-group $names.ResourceGroup --resource-type Microsoft.LoadTestService/loadTests `
    --query "[?name=='$($names.LoadTest)'].location" -o tsv

if ($existing) {
    Write-Host "$($names.LoadTest) exists in $existing; kept."
}
elseif ($PSCmdlet.ShouldProcess($names.LoadTest, "az load create in $($names.ResourceGroup), $Location")) {
    az load create --name $names.LoadTest --resource-group $names.ResourceGroup --location $Location `
        --identity-type SystemAssigned --tags @($names.Tags) --output none
    Write-Host "Created $($names.LoadTest) in $Location."
}

if ($WhatIfPreference) {
    return
}

$principalId = az load show --name $names.LoadTest --resource-group $names.ResourceGroup --query identity.principalId -o tsv
if (-not $principalId) {
    throw "$($names.LoadTest) has no system-assigned identity; az load update --identity-type SystemAssigned, then run again."
}
Write-Host "Identity of $($names.LoadTest): $principalId"

function Grant-Role {
    [CmdletBinding(SupportsShouldProcess)]
    param([string] $Role, [string] $Scope, [string] $What)

    $assigned = az role assignment list --assignee $principalId --role $Role --scope $Scope --query '[].id' -o tsv
    if ($assigned) {
        Write-Host "  $Role on ${What}: assigned already."
        return
    }

    if ($PSCmdlet.ShouldProcess($What, "assign $Role to $($names.LoadTest)")) {
        az role assignment create --assignee-object-id $principalId --assignee-principal-type ServicePrincipal `
            --role $Role --scope $Scope --output none
        Write-Host "  $Role on ${What}: assigned."
    }
}

Write-Host 'Monitoring Reader on the app components (server-side metrics):'
foreach ($kind in 'FunctionApp', 'CosmosAccount', 'AppInsights') {
    Grant-Role -Role 'Monitoring Reader' -Scope (Get-LoadTestResourceId -SubscriptionId $subscriptionId -Kind $kind) -What $names.$kind
}

Write-Host 'Key Vault Secrets User on the two machine keys only:'
$vaultId = Get-LoadTestResourceId -SubscriptionId $subscriptionId -Kind KeyVault
# the list carries no values
$secrets = @(az keyvault secret list --vault-name $names.KeyVault --query '[].name' -o tsv)
$missing = 0
foreach ($secret in $names.ReaderSecret, $names.WriterSecret) {
    if ($secrets -notcontains $secret) {
        Write-Host "  $secret doesn't exist yet: run Initialize-LoadTestData.ps1, then this script again."
        $missing++
        continue
    }

    Grant-Role -Role 'Key Vault Secrets User' -Scope "$vaultId/secrets/$secret" -What "$($names.KeyVault)/$secret"
}

Write-Host ''
Write-Host "Done. Role assignments can take a few minutes to reach Key Vault and Azure Monitor."
if ($missing -gt 0) {
    Write-Host "Missing secrets: $missing. Run this script again after Initialize-LoadTestData.ps1."
}
Write-Host "Check the current price of virtual user hours: https://azure.microsoft.com/pricing/details/load-testing/"
Write-Host "Resource: $resourceId"
