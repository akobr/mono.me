#Requires -Version 7.4
<#
.SYNOPSIS
    Load test (424-244), step 8: switches the API's Flex Consumption sizing to a set of the plan through main.bicep.

.DESCRIPTION
    Runs main.bicep with parameters/prod.bicepparam and three inline overrides, so the template stays the owner of the
    sizing and nothing is changed in the portal:

    | Set | functionInstanceMemoryMB | functionAlwaysReadyInstances | functionMaximumInstanceCount | For          |
    | A   | 512                      | 1                            | 10                           | every profile, production during the credit period |
    | B   | 2048                     | 1                            | 10                           | the step profile |
    | C   | 512                      | 0                            | 10                           | S5 only |
    | D   | 512                      | 1                            | 20                           | the step profile |

    The what-if runs first and must show only the site's functionAppConfig.scaleAndConcurrency (memory, alwaysReady,
    maximumInstanceCount); the create runs after a confirmation (-Confirm:$false skips it). Set A is also the way back
    after the tests. A change of the memory or of the maximum restarts the instances; wait two minutes before a run.

    Needs what every run of main.bicep needs (src/Platform/Deployment/README.md): the owner variables
    PLATFORM_OWNER_EMAIL and PLATFORM_OWNER_OBJECT_ID, and an up-to-date checkout of main. Don't run it while
    Platform.Storyteller.Mcp.yml deploys.

.EXAMPLE
    $env:PLATFORM_OWNER_EMAIL = '<owner email>'
    $env:PLATFORM_OWNER_OBJECT_ID = az ad signed-in-user show --query id -o tsv
    ./load-tests/scripts/Set-LoadTestSizing.ps1 -Set B
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)]
    [ValidateSet('A', 'B', 'C', 'D')]
    [string] $Set
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Import-Module (Join-Path $PSScriptRoot 'LoadTest.Common.psm1') -Force
$names = Get-LoadTestName
$sizing = Get-LoadTestSizingSet -Set $Set

foreach ($variable in 'PLATFORM_OWNER_EMAIL', 'PLATFORM_OWNER_OBJECT_ID') {
    if (-not [Environment]::GetEnvironmentVariable($variable)) {
        throw "$variable is not set (src/Platform/Deployment/README.md, 'Parameters')."
    }
}

Select-LoadTestSubscription | Out-Null
$deployment = Split-Path -Parent (Get-LoadTestFolder)

# the .bicepparam file first, then the overrides (Azure CLI: inline values win over the file)
$arguments = @(
    '--name', 'prod-2s-main'
    '--location', 'swedencentral'
    '--template-file', (Join-Path $deployment 'main.bicep')
    '--parameters', (Join-Path $deployment 'parameters/prod.bicepparam'),
    "functionInstanceMemoryMB=$($sizing.MemoryMB)",
    "functionAlwaysReadyInstances=$($sizing.AlwaysReady)",
    "functionMaximumInstanceCount=$($sizing.MaximumInstances)"
)

Write-Host "Set $Set ($($sizing.Purpose)): $($sizing.MemoryMB) MB, always-ready $($sizing.AlwaysReady), at most $($sizing.MaximumInstances) instances."
Write-Host 'What-if (expect a change of functionAppConfig.scaleAndConcurrency of the site only, or nothing):'
az deployment sub what-if @arguments

if ($PSCmdlet.ShouldProcess($names.FunctionApp, "az deployment sub create with set $Set")) {
    az deployment sub create @arguments --output none
    $current = az resource show --resource-group $names.ResourceGroup --resource-type Microsoft.Web/sites `
        --name $names.FunctionApp --query properties.functionAppConfig.scaleAndConcurrency -o json | ConvertFrom-Json
    $alwaysReady = @($current.alwaysReady | Where-Object name -EQ 'http' | ForEach-Object instanceCount)
    Write-Host "Now: $($current.instanceMemoryMB) MB, always-ready $(if ($alwaysReady) { $alwaysReady[0] } else { 0 }), at most $($current.maximumInstanceCount) instances."
}
