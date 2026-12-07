# The names and guards shared by the load test scripts (424-244, README.md). Every name is production's
# (src/Platform/Deployment/naming.bicep) or the load test's own; the scripts write nowhere else.

Set-StrictMode -Version Latest

$script:LoadTestNames = [pscustomobject]@{
    Subscription   = 'prod-42fornet-sub'
    ResourceGroup  = 'prod-2s-eusec-rg'
    LoadTest       = 'prod-2s-api-lt'
    KeyVault       = 'prod-2s-42fornet-kv'
    FunctionApp    = 'prod-2s-api-fa'
    CosmosAccount  = 'prod-2s-42fornet-cdb'
    AppInsights    = 'prod-2s-api-appi'
    ApiBase        = 'https://api.2s.42for.net/api'
    # the test organization (decision 10: never a customer's): loadtest, project perf, view main
    Project        = 'loadtest.perf'
    View           = 'main'
    ReaderSecret   = 'loadtest-reader-key'
    WriterSecret   = 'loadtest-writer-key'
    Tags           = @('product=2s-platform', 'environment=prod', 'managedBy=manual', 'purpose=load-test')
}

# The sizing sets of the plan (docs/Platform/Deployment/specs/2026-11-10 Load Testing of the Production API.md,
# section 5): memory of an instance in MB, always-ready instances of the HTTP group, maximum instances.
$script:SizingSets = [ordered]@{
    A = [pscustomobject]@{ Name = 'A'; MemoryMB = 512; AlwaysReady = 1; MaximumInstances = 10; CosmosMaxThroughput = 1000; Purpose = 'production during the credit period: every profile' }
    B = [pscustomobject]@{ Name = 'B'; MemoryMB = 2048; AlwaysReady = 1; MaximumInstances = 10; CosmosMaxThroughput = 1000; Purpose = 'bigger instances: the step profile' }
    C = [pscustomobject]@{ Name = 'C'; MemoryMB = 512; AlwaysReady = 0; MaximumInstances = 10; CosmosMaxThroughput = 1000; Purpose = 'no always-ready instance: S5 only' }
    D = [pscustomobject]@{ Name = 'D'; MemoryMB = 512; AlwaysReady = 1; MaximumInstances = 20; CosmosMaxThroughput = 1000; Purpose = 'more instances: the step profile' }
    # Not in the plan of 10 November: the database without its free-tier brake, to see how the API scales and what it
    # really consumes (README.md, "Set E"). Never above 10,000 RU/s: see $script:CosmosCeiling.
    E = [pscustomobject]@{ Name = 'E'; MemoryMB = 512; AlwaysReady = 1; MaximumInstances = 20; CosmosMaxThroughput = 10000; Purpose = 'unthrottled Cosmos DB: the step-high profile' }
    F = [pscustomobject]@{ Name = 'F'; MemoryMB = 2048; AlwaysReady = 1; MaximumInstances = 40; CosmosMaxThroughput = 10000; Purpose = 'bigger and more instances, unthrottled Cosmos DB: the step-highest profile' }
    # 2048 MB without an always-ready instance: production's sizing after the credit period if 424-399 is done; S5 only.
    G = [pscustomobject]@{ Name = 'G'; MemoryMB = 2048; AlwaysReady = 0; MaximumInstances = 10; CosmosMaxThroughput = 1000; Purpose = '2048 MB, no always-ready instance: S5 only' }
}

# The database and its throughput rules. Autoscale can later go down to a tenth of the highest maximum ever set, so a
# maximum above 10,000 RU/s would keep the database above the free tier (1000 RU/s) for good; above 10,000 RU/s Cosmos
# DB may also split physical partitions, which can't be undone.
$script:CosmosDatabase = '42.Platform.2S'
$script:CosmosFreeTier = 1000
$script:CosmosCeiling = 10000

function Get-LoadTestName {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param()

    $script:LoadTestNames
}

function Get-LoadTestSizingSet {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidateSet('A', 'B', 'C', 'D', 'E', 'F', 'G')]
        [string] $Set
    )

    $script:SizingSets[$Set]
}

function Get-LoadTestFolder {
    [CmdletBinding()]
    [OutputType([string])]
    param()

    Split-Path -Parent $PSScriptRoot
}

function Get-LoadTestStatePath {
    # .state/ is git-ignored: machine ids and nothing secret
    [CmdletBinding()]
    [OutputType([string])]
    param()

    $folder = Join-Path (Get-LoadTestFolder) '.state'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    Join-Path $folder 'machines.json'
}

function Assert-LoadTestProject {
    # A guard in every script that writes through sform: the test project and nothing else.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string] $ProjectKey
    )

    if ($ProjectKey -cne $script:LoadTestNames.Project) {
        throw "The load test scripts write only to $($script:LoadTestNames.Project), not to '$ProjectKey'."
    }
}

function Select-LoadTestSubscription {
    # Selects production's subscription and returns its id; stops when the signed-in account can't see it.
    [CmdletBinding()]
    [OutputType([string])]
    param()

    az account set --subscription $script:LoadTestNames.Subscription
    $id = az account show --query id -o tsv
    if (-not $id) {
        throw "No subscription $($script:LoadTestNames.Subscription): az login first."
    }

    $id
}

function Get-LoadTestResourceId {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]
        [string] $SubscriptionId,

        [Parameter(Mandatory)]
        [ValidateSet('FunctionApp', 'CosmosAccount', 'AppInsights', 'KeyVault', 'LoadTest')]
        [string] $Kind
    )

    $names = $script:LoadTestNames
    $group = "/subscriptions/$SubscriptionId/resourceGroups/$($names.ResourceGroup)/providers"
    switch ($Kind) {
        'FunctionApp' { "$group/Microsoft.Web/sites/$($names.FunctionApp)" }
        'CosmosAccount' { "$group/Microsoft.DocumentDB/databaseAccounts/$($names.CosmosAccount)" }
        'AppInsights' { "$group/microsoft.insights/components/$($names.AppInsights)" }
        'KeyVault' { "$group/Microsoft.KeyVault/vaults/$($names.KeyVault)" }
        'LoadTest' { "$group/Microsoft.LoadTestService/loadTests/$($names.LoadTest)" }
    }
}


function Get-LoadTestCosmosThroughput {
    # The database's autoscale maximum and the lowest maximum Cosmos DB still allows (minimumThroughput).
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param()

    $names = $script:LoadTestNames
    $throughput = az cosmosdb sql database throughput show --resource-group $names.ResourceGroup `
        --account-name $names.CosmosAccount --name $script:CosmosDatabase -o json | ConvertFrom-Json
    [pscustomobject]@{
        MaxThroughput     = [int]$throughput.resource.autoscaleSettings.maxThroughput
        MinimumThroughput = [int]$throughput.resource.minimumThroughput
    }
}

function Assert-LoadTestCosmosTarget {
    # Refuses a maximum above the ceiling, and one below what Cosmos DB still allows.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [int] $MaxThroughput
    )

    if ($MaxThroughput -gt $script:CosmosCeiling -or $MaxThroughput -lt $script:CosmosFreeTier) {
        throw "The load test sets the database's maximum between $($script:CosmosFreeTier) and $($script:CosmosCeiling) RU/s only, not $MaxThroughput."
    }

    $current = Get-LoadTestCosmosThroughput
    if ($current.MinimumThroughput -gt $MaxThroughput) {
        throw "Cosmos DB allows the database no maximum below $($current.MinimumThroughput) RU/s now, so $MaxThroughput can't be set."
    }

    $current
}

function Get-LoadTestCosmosLimit {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param()

    [pscustomobject]@{ Database = $script:CosmosDatabase; FreeTier = $script:CosmosFreeTier; Ceiling = $script:CosmosCeiling }
}

function ConvertTo-PlainText {
    # sform colours its output even when redirected
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory, ValueFromPipeline)]
        [AllowEmptyString()]
        [string] $Text
    )

    process {
        $Text -replace "`e\[[0-9;?]*[A-Za-z]", ''
    }
}

Export-ModuleMember -Function Get-LoadTestName, Get-LoadTestSizingSet, Get-LoadTestFolder, Get-LoadTestStatePath, `
    Assert-LoadTestProject, Select-LoadTestSubscription, Get-LoadTestResourceId, Get-LoadTestCosmosThroughput, `
    Assert-LoadTestCosmosTarget, Get-LoadTestCosmosLimit, ConvertTo-PlainText
