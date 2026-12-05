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
    A = [pscustomobject]@{ Name = 'A'; MemoryMB = 512; AlwaysReady = 1; MaximumInstances = 10; Purpose = 'production during the credit period: every profile' }
    B = [pscustomobject]@{ Name = 'B'; MemoryMB = 2048; AlwaysReady = 1; MaximumInstances = 10; Purpose = 'bigger instances: the step profile' }
    C = [pscustomobject]@{ Name = 'C'; MemoryMB = 512; AlwaysReady = 0; MaximumInstances = 10; Purpose = 'no always-ready instance: S5 only' }
    D = [pscustomobject]@{ Name = 'D'; MemoryMB = 512; AlwaysReady = 1; MaximumInstances = 20; Purpose = 'more instances: the step profile' }
}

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
        [ValidateSet('A', 'B', 'C', 'D')]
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
    Assert-LoadTestProject, Select-LoadTestSubscription, Get-LoadTestResourceId, ConvertTo-PlainText
