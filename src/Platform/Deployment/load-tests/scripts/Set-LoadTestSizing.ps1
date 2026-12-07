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
    | E   | 512                      | 1                            | 20                           | step-high, with Cosmos DB at 10,000 RU/s |
    | F   | 2048                     | 1                            | 40                           | step-highest, with Cosmos DB at 10,000 RU/s |
    | G   | 2048                     | 0                            | 10                           | S5 only (cold start of 2048 MB) |

    Sets E and F also lift the free-tier brake of Cosmos DB for its run: the account's limit (cosmosTotalThroughputLimit, an
    inline override of the same main.bicep run) and the autoscale maximum of the database 42.Platform.2S go to
    10,000 RU/s. Raising, the account's limit goes first; lowering (any set of 1000 RU/s after E or F), the database goes first and
    the account's limit after it, because the account refuses a limit below the database's maximum. The script never
    sets a maximum above 10,000 RU/s (autoscale can later go down to a tenth of the highest maximum ever set, so more
    would keep the database above the free tier for good), and it checks Cosmos DB's minimumThroughput before and after.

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
    [ValidateSet('A', 'B', 'C', 'D', 'E', 'F', 'G')]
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
$cosmos = Get-LoadTestCosmosLimit
$target = $sizing.CosmosMaxThroughput
$before = Assert-LoadTestCosmosTarget -MaxThroughput $target
$raising = $target -gt $before.MaxThroughput
$lowering = $target -lt $before.MaxThroughput
Write-Host "Cosmos DB $($cosmos.Database): autoscale maximum $($before.MaxThroughput) RU/s (the lowest allowed $($before.MinimumThroughput)); set $Set wants $target."

# the .bicepparam file first, then the overrides (Azure CLI: inline values win over the file). While lowering, the
# account's limit stays at the current maximum in this run and goes down after the database.
$accountLimit = if ($lowering) { $before.MaxThroughput } else { $target }
function Get-DeploymentArgument {
    param([int] $Limit)

    @(
        '--name', 'prod-2s-main'
        '--location', 'swedencentral'
        '--template-file', (Join-Path $deployment 'main.bicep')
        '--parameters', (Join-Path $deployment 'parameters/prod.bicepparam'),
        "functionInstanceMemoryMB=$($sizing.MemoryMB)",
        "functionAlwaysReadyInstances=$($sizing.AlwaysReady)",
        "functionMaximumInstanceCount=$($sizing.MaximumInstances)",
        "cosmosTotalThroughputLimit=$Limit"
    )
}

function Set-DatabaseMaximum {
    [CmdletBinding(SupportsShouldProcess)]
    param([int] $MaxThroughput)

    if ($PSCmdlet.ShouldProcess("$($names.CosmosAccount)/$($cosmos.Database)", "autoscale maximum $MaxThroughput RU/s")) {
        az cosmosdb sql database throughput update --resource-group $names.ResourceGroup --account-name $names.CosmosAccount `
            --name $cosmos.Database --max-throughput $MaxThroughput --output none
    }
}

$arguments = Get-DeploymentArgument -Limit $accountLimit
Write-Host "Set $Set ($($sizing.Purpose)): $($sizing.MemoryMB) MB, always-ready $($sizing.AlwaysReady), at most $($sizing.MaximumInstances) instances, Cosmos DB $target RU/s."
Write-Host 'What-if (expect functionAppConfig.scaleAndConcurrency of the site, and with set E or after it the capacity of the Cosmos DB account, nothing else):'
az deployment sub what-if @arguments

if (-not $PSCmdlet.ShouldProcess($names.FunctionApp, "az deployment sub create with set $Set")) {
    return
}

if ($lowering) {
    # the database first: the account refuses a limit below the database's maximum
    Set-DatabaseMaximum -MaxThroughput $target
}

az deployment sub create @arguments --output none

if ($raising) {
    Set-DatabaseMaximum -MaxThroughput $target
}
elseif ($lowering) {
    az deployment sub create @(Get-DeploymentArgument -Limit $target) --output none
}

$current = az resource show --resource-group $names.ResourceGroup --resource-type Microsoft.Web/sites `
    --name $names.FunctionApp --query properties.functionAppConfig.scaleAndConcurrency -o json | ConvertFrom-Json
$alwaysReady = @($current.alwaysReady | Where-Object name -EQ 'http' | ForEach-Object instanceCount)
$after = Get-LoadTestCosmosThroughput
Write-Host "Now: $($current.instanceMemoryMB) MB, always-ready $(if ($alwaysReady) { $alwaysReady[0] } else { 0 }), at most $($current.maximumInstanceCount) instances; Cosmos DB maximum $($after.MaxThroughput) RU/s, the lowest allowed $($after.MinimumThroughput)."
if ($after.MinimumThroughput -gt $cosmos.FreeTier) {
    Write-Warning "Cosmos DB no longer allows the database to go back to $($cosmos.FreeTier) RU/s (lowest $($after.MinimumThroughput)): the free tier no longer covers it. Check before the credit period ends."
}
