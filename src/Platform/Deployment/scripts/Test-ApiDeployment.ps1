#Requires -Version 7.4

<#
.SYNOPSIS
    Checks that the Storyteller API runs a commit and works: the check of a deployment (424-395).

.DESCRIPTION
    Runs Test-ApiDeployment of ApiDeployment.psm1 and prints a report of its three checks:

    1. Availability: v1/auth/configuration answers 200 with the expected identity provider (retried for up to
       -TimeoutSeconds: a cold start, the restart after a deployment).
    2. Build: v1/health/build reports -ExpectedCommit (within the same -TimeoutSeconds).
    3. Smoke read: the resolved configuration -SmokeKey, read with the API key of the smoke machine, holds a resolved
       Standard secret at -SmokeProperty (timeouts and 5xx retried for up to -SmokeTimeoutSeconds).

    The deployment workflow Platform.Storyteller.Api.Functions.yml runs it after each deployment and rollback; run it
    after a deployment by hand too (runbook, phase 11.1). The smoke project, its machine and the environment entries are
    in the runbook (section 7 of the spec).

    The smoke key comes from -SmokeKey or the variable STORYTELLER_SMOKE_KEY, the property from -SmokeProperty or
    STORYTELLER_SMOKE_PROPERTY (secret when both are empty), the API key from -SmokeApiKey or the variable
    STORYTELLER_SMOKE_API_KEY. Neither the API key nor the secret's value is printed or written.

    -ResultPath writes the result as JSON: { Passed, ExpectedCommit, RunningCommit, BuiltAt, Release, StartedAt,
    FinishedAt, Checks: [ { Name, Passed, Detail } ] }. The script throws (exit code 1) when the check fails, after the
    report and the result file.

.PARAMETER BaseUrl
    The base of the API.

.PARAMETER ExpectedCommit
    The full commit that should run (git rev-parse HEAD).

.PARAMETER ExpectedProvider
    The identity provider the API must report.

.PARAMETER SmokeKey
    The full key of the smoke configuration, @{organization}.{project}.{view}.{annotation key}; STORYTELLER_SMOKE_KEY
    when not given.

.PARAMETER SmokeProperty
    The dotted path of the bound secret in the configuration's content; STORYTELLER_SMOKE_PROPERTY, else secret.

.PARAMETER SmokeApiKey
    The API key of the smoke machine; STORYTELLER_SMOKE_API_KEY when not given.

.PARAMETER TimeoutSeconds
    How long the availability and build checks may take together.

.PARAMETER SmokeTimeoutSeconds
    How long the smoke read may retry timeouts and 5xx.

.PARAMETER RetryIntervalSeconds
    The pause between attempts.

.PARAMETER RequestTimeoutSeconds
    The timeout of one request.

.PARAMETER ResultPath
    Where to write the result as JSON.

.EXAMPLE
    $env:STORYTELLER_SMOKE_KEY = '@ops.deploy-check.default.rst.api'
    ./scripts/Test-ApiDeployment.ps1 -ExpectedCommit (git rev-parse HEAD) -SmokeApiKey (Read-Host -AsSecureString 'API key of the smoke machine')

.EXAMPLE
    ./scripts/Test-ApiDeployment.ps1 -ExpectedCommit $commit -SmokeKey $env:STORYTELLER_SMOKE_KEY -ResultPath "$env:RUNNER_TEMP/check.json"
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string] $BaseUrl = 'https://api.2s.42for.net/api',

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string] $ExpectedCommit,

    [ValidateNotNullOrEmpty()]
    [string] $ExpectedProvider = 'AuthKit',

    [string] $SmokeKey = '',

    [string] $SmokeProperty = '',

    [securestring] $SmokeApiKey,

    [ValidateRange(1, 3600)]
    [int] $TimeoutSeconds = 300,

    [ValidateRange(1, 3600)]
    [int] $SmokeTimeoutSeconds = 60,

    [ValidateRange(0, 600)]
    [double] $RetryIntervalSeconds = 10,

    [ValidateRange(1, 600)]
    [int] $RequestTimeoutSeconds = 30,

    [string] $ResultPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'ApiDeployment.psm1') -Force

if (-not $SmokeKey) {
    $SmokeKey = "$env:STORYTELLER_SMOKE_KEY"
}

if (-not $SmokeKey) {
    throw 'No smoke key: pass -SmokeKey @{organization}.{project}.{view}.{annotation key} or set STORYTELLER_SMOKE_KEY (runbook, phase 11.1).'
}

if (-not $SmokeProperty) {
    $SmokeProperty = "$env:STORYTELLER_SMOKE_PROPERTY"
}

if (-not $SmokeProperty) {
    $SmokeProperty = 'secret'
}

$ownsKey = $false
if ($null -eq $SmokeApiKey -or $SmokeApiKey.Length -eq 0) {
    if (-not $env:STORYTELLER_SMOKE_API_KEY) {
        throw 'No API key of the smoke machine: pass -SmokeApiKey (Read-Host -AsSecureString) or set STORYTELLER_SMOKE_API_KEY (runbook, phase 11.1).'
    }

    # Character by character: the key never becomes an argument of a command.
    $SmokeApiKey = [securestring]::new()
    foreach ($character in $env:STORYTELLER_SMOKE_API_KEY.ToCharArray()) {
        $SmokeApiKey.AppendChar($character)
    }

    $SmokeApiKey.MakeReadOnly()
    $ownsKey = $true
}

Write-Host "Checking $BaseUrl for the commit $($ExpectedCommit.ToLowerInvariant()) (smoke key $SmokeKey, property $SmokeProperty)."
try {
    $checkParameters = @{
        BaseUrl               = $BaseUrl
        ExpectedCommit        = $ExpectedCommit
        ExpectedProvider      = $ExpectedProvider
        SmokeKey              = $SmokeKey
        SmokeProperty         = $SmokeProperty
        SmokeApiKey           = $SmokeApiKey
        TimeoutSeconds        = $TimeoutSeconds
        SmokeTimeoutSeconds   = $SmokeTimeoutSeconds
        RetryIntervalSeconds  = $RetryIntervalSeconds
        RequestTimeoutSeconds = $RequestTimeoutSeconds
    }
    $result = Test-ApiDeployment @checkParameters
}
finally {
    if ($ownsKey) {
        $SmokeApiKey.Dispose()
    }
}

foreach ($check in $result.Checks) {
    $label = if ($null -eq $check.Passed) { 'NOT RUN' } elseif ($check.Passed) { 'PASSED' } else { 'FAILED' }
    Write-Host ('  {0,-8} {1}: {2}' -f $label, $check.Name, $check.Detail)
}

$running = if ($result.RunningCommit) { $result.RunningCommit } else { 'unknown' }
Write-Host "Running commit: $running"
if ($result.BuiltAt) {
    Write-Host "Built at:       $($result.BuiltAt)"
}

if ($result.Release) {
    Write-Host "Sentry release: $($result.Release)"
}

if ($ResultPath) {
    $result | ConvertTo-Json -Depth 5 | Set-Content -Path $ResultPath -Encoding utf8NoBOM
    Write-Host "Result written to $ResultPath."
}

if (-not $result.Passed) {
    $failed = @($result.Checks | Where-Object { $_.Passed -eq $false })[0]
    throw "The check of $($result.ExpectedCommit) failed: $($failed.Name): $($failed.Detail)"
}

Write-Host "Passed: production runs $($result.ExpectedCommit) and it works."
