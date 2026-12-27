#Requires -Version 7.4
<#
.SYNOPSIS
    Load test (424-244), step 10: removes everything of the load test that holds a credential or costs money.

.DESCRIPTION
    By 7 December 2026, after the last run:

    1. deletes the two machines of loadtest.perf (their ids from load-tests/.state/machines.json, or -MachineId);
    2. deletes every key/value pair of loadtest.perf/main (an empty 2s.key-values.v1 imported with --mode replace) and
       purges them (sform story kv purge --prefix ''). The purge of secrets needs the Administrator role and a recent
       sign-in: sign in again first. The project's key/value policy stays as it is: it gives secrets to every machine
       whose scopes allow it, the default of every project, and no machine and no secret is left here. Production offers
       no certificates, so it refuses to limit them to machines with one;
    3. deletes the vault secrets loadtest-reader-key and loadtest-writer-key (a soft delete: purge protection keeps them
       until the retention ends; the machines they belonged to are gone);
    4. removes the role assignments of the load testing identity, then the resource prod-2s-api-lt with its tests and
       results (download the reports you link in the results first). An assignment under a delete lock (the Cosmos DB
       account's do-not-delete) is kept with a warning: without its identity it grants nothing.

    Left on purpose, and printed at the end: the organization loadtest with its annotations and configurations (it is a
    test organization, decision 10; its Owner deletes it with sform account points delete loadtest) and the project's
    Standard key in the vault (sform story kv policy -p loadtest.perf shows its id), which goes with the organization.

    The sizing goes back with Set-LoadTestSizing.ps1 -Set A, and after the credit period with the runbook's
    "The credit period" (functionAlwaysReadyInstances = 0 through a pull request). Each step asks for a confirmation
    (-Confirm:$false skips them); a step whose target is gone already is skipped.

.EXAMPLE
    ./load-tests/scripts/Remove-LoadTestResources.ps1
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [string[]] $MachineId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Import-Module (Join-Path $PSScriptRoot 'LoadTest.Common.psm1') -Force
$names = Get-LoadTestName
$project = $names.Project
$view = $names.View
Assert-LoadTestProject -ProjectKey $project
$statePath = Get-LoadTestStatePath
$subscriptionId = Select-LoadTestSubscription

# 1. the machines
$state = if (Test-Path $statePath) { Get-Content $statePath -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
$machines = if ($MachineId) { $MachineId } else { @($state.Values) }

foreach ($id in $machines) {
    if ($PSCmdlet.ShouldProcess("$project machine $id", 'sform account machine delete')) {
        try {
            sform account machine delete $id -p $project
        }
        catch {
            Write-Warning "The machine $id wasn't deleted (gone already?): $($_.Exception.Message)"
        }
    }
}

if ($machines -and -not $WhatIfPreference) {
    Remove-Item $statePath -ErrorAction SilentlyContinue
}

# 2. the key/value pairs of the test view
if ($PSCmdlet.ShouldProcess("$project/$view", 'delete and purge every key/value pair')) {
    $empty = Join-Path ([IO.Path]::GetTempPath()) "loadtest-empty-$([guid]::NewGuid().ToString('N')).json"
    try {
        Set-Content -Path $empty -Value '{ "Format": "2s.key-values.v1", "Items": [] }' -Encoding utf8NoBOM
        # 42 is sform's "no work needed": nothing left to delete or purge (a second run)
        $PSNativeCommandUseErrorActionPreference = $false
        sform story kv import $empty --mode replace -p $project -v $view -y
        if ($LASTEXITCODE -notin 0, 42) { throw "sform story kv import failed with exit code $LASTEXITCODE." }
        sform story kv purge --prefix '' -p $project -v $view -y
        if ($LASTEXITCODE -notin 0, 42) { throw "sform story kv purge failed with exit code $LASTEXITCODE." }
    }
    finally {
        $PSNativeCommandUseErrorActionPreference = $true
        Remove-Item $empty -ErrorAction SilentlyContinue
    }
}

# 3. the vault secrets (soft delete)
$secrets = @(az keyvault secret list --vault-name $names.KeyVault --query '[].name' -o tsv)
foreach ($secret in $names.ReaderSecret, $names.WriterSecret) {
    if ($secrets -contains $secret -and $PSCmdlet.ShouldProcess("$($names.KeyVault)/$secret", 'az keyvault secret delete')) {
        az keyvault secret delete --vault-name $names.KeyVault --name $secret --output none
    }
}

# 4. the identity's role assignments, then the resource
$exists = az resource list --resource-group $names.ResourceGroup --resource-type Microsoft.LoadTestService/loadTests `
    --query "[?name=='$($names.LoadTest)'].name" -o tsv

if ($exists) {
    $principalId = az load show --name $names.LoadTest --resource-group $names.ResourceGroup --query identity.principalId -o tsv
    if ($principalId) {
        $locked = 0
        $assignments = @(az role assignment list --assignee $principalId --all --query '[].id' -o tsv)
        $PSNativeCommandUseErrorActionPreference = $false
        foreach ($assignment in $assignments) {
            if ($PSCmdlet.ShouldProcess($assignment, 'az role assignment delete')) {
                # A delete lock on the scope (the Cosmos DB account's do-not-delete) refuses the delete of its role
                # assignments too. Kept then: once the resource and its identity are gone, the assignment grants
                # nothing and shows as an unknown identity.
                $output = az role assignment delete --ids $assignment --output none 2>&1
                if ($LASTEXITCODE -ne 0) {
                    if ("$output" -match 'ScopeLocked') {
                        Write-Warning "Kept $assignment (its scope has a delete lock); it grants nothing once $($names.LoadTest) is gone."
                        $locked++
                    }
                    else {
                        throw "az role assignment delete failed for ${assignment}: $output"
                    }
                }
            }
        }
    }

    $PSNativeCommandUseErrorActionPreference = $true

    if ($PSCmdlet.ShouldProcess($names.LoadTest, 'az load delete')) {
        az load delete --name $names.LoadTest --resource-group $names.ResourceGroup --yes --output none
    }
}
else {
    Write-Host "$($names.LoadTest) doesn't exist; nothing to remove there."
}

# set E lifts the database's maximum: it must be back at the free tier
$database = Get-LoadTestCosmosThroughput
$limits = Get-LoadTestCosmosLimit
if ($database.MaxThroughput -ne $limits.FreeTier) {
    Write-Warning ("Cosmos DB still runs at $($database.MaxThroughput) RU/s: run Set-LoadTestSizing.ps1 -Set A, which puts the " +
        "database and the account's limit back to $($limits.FreeTier) RU/s.")
}
elseif ($database.MinimumThroughput -gt $limits.FreeTier) {
    Write-Warning "Cosmos DB allows the database no maximum below $($database.MinimumThroughput) RU/s: the free tier no longer covers it."
}

Write-Host ''
Write-Host 'Left on purpose:'
Write-Host "- the organization loadtest with the annotations and configurations of $project/$view (its Owner deletes it with: sform account points delete loadtest);"
if ((Get-Variable locked -ValueOnly -ErrorAction Ignore) -gt 0) {
    Write-Host "- $locked role assignment(s) of the deleted identity under a delete lock (they grant nothing; remove them with the lock lifted, if you like);"
}
Write-Host "- the project's Standard key in $($names.KeyVault) (sform story kv policy -p $project shows its id)."
Write-Host 'Next: Set-LoadTestSizing.ps1 -Set A, and on 7 December the runbook''s "The credit period".'
Write-Host "Subscription: $subscriptionId"
