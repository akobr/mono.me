#Requires -Version 7.4
<#
.SYNOPSIS
    Load test (424-244): creates or updates the Azure Load Testing test of a profile and starts a run of it.

.DESCRIPTION
    Stages config/<profile>.yaml with locustfile.py and data/keys.json into load-tests/.staging/<profile>/ (git-ignored),
    puts the subscription id into its resource ids, creates or updates the test 2s-api-<profile> in prod-2s-api-lt
    (az load test create|update --load-test-config-file), and starts the run <profile>-<set>-<yyyyMMdd-HHmm> with
    LOAD_TEST_RUN_ID set to it, which every request sends as X-Load-Test.

    -Set names the sizing the API runs (Set-LoadTestSizing.ps1); the script reads the Function App and stops when its
    memory, always-ready instances or maximum differ from the set, so a report is never labelled with the wrong sizing.

    -Stage n is the fallback of the step profile when Azure Load Testing ignores Locust's LoadTestShape (README.md,
    "When the step shape is ignored"): stage n alone (10, 25, 50 or 100 requests a second for 5 minutes) as a run of the
    step test with fixed users.

    The run goes on in Azure after the script ends (-Wait waits for it). Stop it early with
    az load test-run stop --load-test-resource prod-2s-api-lt -g prod-2s-eusec-rg --test-run-id <run id> --yes

.EXAMPLE
    ./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile baseline -Set A
    ./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile step -Set B
    ./load-tests/scripts/Invoke-LoadTest.ps1 -LoadProfile step -Set A -Stage 2
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateSet('baseline', 'step', 'spike', 'soak', 'step-high', 'step-highest')]
    [string] $LoadProfile,

    [Parameter(Mandatory)]
    [ValidateSet('A', 'B', 'C', 'D', 'E', 'F', 'G')]
    [string] $Set,

    [ValidateRange(1, 4)]
    [int] $Stage,

    [switch] $Wait,

    [switch] $SkipSizingCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Import-Module (Join-Path $PSScriptRoot 'LoadTest.Common.psm1') -Force
$names = Get-LoadTestName
$sizing = Get-LoadTestSizingSet -Set $Set
$folder = Get-LoadTestFolder

if ($Stage -and $LoadProfile -ne 'step') {
    throw '-Stage belongs to the step profile.'
}

$subscriptionId = Select-LoadTestSubscription
az extension add --name load --upgrade --only-show-errors --output none

# the sizing the API runs now must be the set's
if (-not $SkipSizingCheck) {
    $current = az resource show --resource-group $names.ResourceGroup --resource-type Microsoft.Web/sites `
        --name $names.FunctionApp --query properties.functionAppConfig.scaleAndConcurrency -o json | ConvertFrom-Json
    $alwaysReady = @($current.alwaysReady | Where-Object name -EQ 'http' | ForEach-Object instanceCount)
    $currentAlwaysReady = if ($alwaysReady) { [int]$alwaysReady[0] } else { 0 }

    if ($current.instanceMemoryMB -ne $sizing.MemoryMB -or $currentAlwaysReady -ne $sizing.AlwaysReady -or
        $current.maximumInstanceCount -ne $sizing.MaximumInstances) {
        throw ("$($names.FunctionApp) runs $($current.instanceMemoryMB) MB, always-ready $currentAlwaysReady, at most " +
            "$($current.maximumInstanceCount) instances, not set $Set; run Set-LoadTestSizing.ps1 -Set $Set first.")
    }

    $database = Get-LoadTestCosmosThroughput
    if ($database.MaxThroughput -ne $sizing.CosmosMaxThroughput) {
        throw "Cosmos DB runs at $($database.MaxThroughput) RU/s, not the $($sizing.CosmosMaxThroughput) of set $Set; run Set-LoadTestSizing.ps1 -Set $Set first."
    }
}

# stage the files: the YAML names them without folders, and the resource ids get the subscription
$staging = Join-Path $folder ".staging/$LoadProfile"
New-Item -ItemType Directory -Force -Path $staging | Out-Null
Copy-Item (Join-Path $folder 'locustfile.py') $staging -Force
Copy-Item (Join-Path $folder 'data/keys.json') $staging -Force
$configuration = (Get-Content (Join-Path $folder "config/$LoadProfile.yaml") -Raw).Replace('${SUBSCRIPTION_ID}', $subscriptionId)
$configurationPath = Join-Path $staging "$LoadProfile.yaml"
Set-Content -Path $configurationPath -Value $configuration -Encoding utf8NoBOM -NoNewline

$testId = "2s-api-$LoadProfile"
$exists = az load test list --load-test-resource $names.LoadTest --resource-group $names.ResourceGroup `
    --query "[?testId=='$testId'].testId" -o tsv

if ($PSCmdlet.ShouldProcess($testId, $(if ($exists) { 'az load test update' } else { 'az load test create' }))) {
    $verb = if ($exists) { 'update' } else { 'create' }
    az load test $verb --load-test-resource $names.LoadTest --resource-group $names.ResourceGroup --test-id $testId `
        --load-test-config-file $configurationPath --output none
    Write-Host "Test $testId ${verb}d from $configurationPath."
}

$started = [DateTimeOffset]::UtcNow
$suffix = if ($Stage) { "-stage$Stage" } else { '' }
$runId = "$LoadProfile-$($Set.ToLowerInvariant())$suffix-$($started.ToString('yyyyMMdd-HHmm'))"
$environment = @("LOAD_TEST_RUN_ID=$runId")

if ($Stage) {
    $users = @(10, 25, 50, 100)[$Stage - 1]
    # no shape: the fixed users of the stage for 5 minutes
    $environment += @('LOAD_PROFILE=none', "LOCUST_USERS=$users", 'LOCUST_SPAWN_RATE=10', 'LOCUST_RUN_TIME=300')
}

$description = "Set $Set ($($sizing.MemoryMB) MB, always-ready $($sizing.AlwaysReady), max $($sizing.MaximumInstances))$suffix"
if (-not $PSCmdlet.ShouldProcess($runId, "az load test-run create of $testId")) {
    return
}

$runArguments = @(
    '--load-test-resource', $names.LoadTest
    '--resource-group', $names.ResourceGroup
    '--test-id', $testId
    '--test-run-id', $runId
    '--display-name', $runId
    '--description', $description
    '--env'
) + $environment

if (-not $Wait) {
    $runArguments += '--no-wait'
}

az load test-run create @runArguments --output none

Write-Host ''
Write-Host "Run $runId of $testId started at $($started.ToString('u')) (UTC)."
Write-Host "Status:  az load test-run show --load-test-resource $($names.LoadTest) -g $($names.ResourceGroup) --test-run-id $runId --query '{status:status, result:testResult}' -o table"
Write-Host "Stop:    az load test-run stop --load-test-resource $($names.LoadTest) -g $($names.ResourceGroup) --test-run-id $runId --yes"
Write-Host "Report:  the portal, $($names.LoadTest) > Tests > $testId > $runId"
Write-Host "App Insights window: requests | where timestamp between (datetime($($started.ToString('s'))Z) .. 1h) (README.md, 'Finding a run')"
