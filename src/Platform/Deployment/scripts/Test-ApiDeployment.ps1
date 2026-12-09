#Requires -Version 7.4

<#
.SYNOPSIS
    Checks that the Storyteller API runs a commit and works: the check of a deployment (424-395).

.DESCRIPTION
    Runs Test-ApiDeployment of ApiDeployment.psm1 and prints a report of its three checks:

    1. Availability: v1/auth/configuration answers 200 with the expected identity provider (retried for up to
       -TimeoutSeconds: a cold start, the restart after a deployment).
    2. Build: v1/health/build reports -ExpectedCommit (within the same -TimeoutSeconds); skipped with -SkipBuildCheck.
    3. Smoke read: the resolved configuration -SmokeKey, read with the API key of the smoke machine, holds a resolved
       secret at -SmokeProperty, bound there with @secret(<key>) (timeouts and 5xx retried for up to
       -SmokeTimeoutSeconds).

    The deployment workflow Platform.Storyteller.Api.Functions.yml runs it after each deployment and rollback; run it
    after a deployment by hand too (runbook, phase 11.1). The smoke configuration, its machine and the environment entries are
    in the runbook (section 7 of the spec).

    The smoke key comes from -SmokeKey or the variable STORYTELLER_SMOKE_KEY, the property from -SmokeProperty or
    STORYTELLER_SMOKE_PROPERTY (secret when both are empty), the API key from -SmokeApiKey or the variable
    STORYTELLER_SMOKE_API_KEY. Neither the API key nor the secret's value is printed or written.

    -ResultPath writes the result as JSON: { Passed, ExpectedCommit, RunningCommit, BuiltAt, Release, StartedAt,
    FinishedAt, Checks: [ { Name, Passed, Detail } ] }. The script throws (exit code 1) when the check fails, after the
    report and the result file. When the check can't run at all (no smoke key or API key, a smoke key that is not a full
    key, an API key that is not an AccessKey, anything unexpected), the result file still gets a failed result with one check,
    Check, whose detail says why, and the script throws.

.PARAMETER BaseUrl
    The base of the API.

.PARAMETER ExpectedCommit
    The full commit that should run (git rev-parse HEAD). Required unless -SkipBuildCheck.

.PARAMETER SkipBuildCheck
    Doesn't check the commit of the running build: for a check by hand of a build that predates GET v1/health/build
    (a rollback by hand to a commit from before 424-395). The availability and the smoke read decide alone.

.PARAMETER ValidateOnly
    Only checks that the smoke key and the API key are given and well-formed, and calls nothing: the workflow does so
    before it deploys. The running build is not asked, so a deployment that repairs it is not held back.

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
    $env:STORYTELLER_SMOKE_KEY = '@42dotnet.deploy-check.default.rst.storyteller-api'
    ./scripts/Test-ApiDeployment.ps1 -ExpectedCommit (git rev-parse HEAD) -SmokeApiKey (Read-Host -AsSecureString 'API key of the smoke machine')

.EXAMPLE
    ./scripts/Test-ApiDeployment.ps1 -ExpectedCommit $commit -SmokeKey $env:STORYTELLER_SMOKE_KEY -ResultPath "$env:RUNNER_TEMP/check.json"

.EXAMPLE
    # After a rollback by hand to a build from before GET v1/health/build: it answers and reads the secret.
    ./scripts/Test-ApiDeployment.ps1 -SkipBuildCheck -SmokeApiKey (Read-Host -AsSecureString 'API key of the smoke machine')
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string] $BaseUrl = 'https://api.2s.42for.net/api',

    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string] $ExpectedCommit,

    [switch] $SkipBuildCheck,

    [switch] $ValidateOnly,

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

function Write-ResultFile {
    param([object] $Result, [string] $Path)

    $Result | ConvertTo-Json -Depth 5 | Set-Content -Path $Path -Encoding utf8NoBOM
    Write-Host "Result written to $Path."
}

function Hide-SmokeApiKey {
    # The text with the API key of the smoke machine (given or from the variable) replaced by ***.
    param([AllowEmptyString()] [string] $Text, [AllowNull()] [securestring] $Key)

    $known = [System.Collections.Generic.List[string]]::new()
    $known.Add("$env:STORYTELLER_SMOKE_API_KEY")
    if ($null -ne $Key) {
        $known.Add([System.Net.NetworkCredential]::new('', $Key).Password)
    }

    foreach ($secret in $known) {
        if ($secret) {
            $Text = $Text.Replace($secret, '***')
        }
    }

    $known = $null
    $Text
}

$startedAt = [datetimeoffset]::UtcNow
$ownsKey = $false
try {
    if (-not $SkipBuildCheck -and -not $ValidateOnly -and -not $ExpectedCommit) {
        throw 'No expected commit: pass -ExpectedCommit (git rev-parse HEAD), or -SkipBuildCheck to check a build that predates GET v1/health/build without its commit.'
    }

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

    if ($null -eq $SmokeApiKey -or $SmokeApiKey.Length -eq 0) {
        if (-not $env:STORYTELLER_SMOKE_API_KEY) {
            throw 'No API key of the smoke machine: pass -SmokeApiKey (Read-Host -AsSecureString) or set STORYTELLER_SMOKE_API_KEY (runbook, phase 11.1).'
        }

        # Character by character: the key never becomes an argument of a command.
        $SmokeApiKey = [securestring]::new()
        $ownsKey = $true
        foreach ($character in $env:STORYTELLER_SMOKE_API_KEY.ToCharArray()) {
            $SmokeApiKey.AppendChar($character)
        }

        $SmokeApiKey.MakeReadOnly()
    }

    if ($ValidateOnly) {
        Assert-ApiSmokeSetting -SmokeKey $SmokeKey -SmokeApiKey $SmokeApiKey
        Write-Host 'The smoke key and the API key of the smoke machine are well-formed; nothing was called.'
        return
    }

    $target = if ($SkipBuildCheck) { 'without checking the commit of its build (-SkipBuildCheck)' } else { "for the commit $($ExpectedCommit.ToLowerInvariant())" }
    Write-Host (Hide-SmokeApiKey -Text "Checking $BaseUrl $target (smoke key $SmokeKey, property $SmokeProperty)." -Key $SmokeApiKey)
    $checkParameters = @{
        BaseUrl               = $BaseUrl
        ExpectedProvider      = $ExpectedProvider
        SmokeKey              = $SmokeKey
        SmokeProperty         = $SmokeProperty
        SmokeApiKey           = $SmokeApiKey
        TimeoutSeconds        = $TimeoutSeconds
        SmokeTimeoutSeconds   = $SmokeTimeoutSeconds
        RetryIntervalSeconds  = $RetryIntervalSeconds
        RequestTimeoutSeconds = $RequestTimeoutSeconds
    }

    # An empty -ExpectedCommit would fail the module's pattern: it is passed only when given.
    if ($ExpectedCommit) {
        $checkParameters.ExpectedCommit = $ExpectedCommit
    }

    if ($SkipBuildCheck) {
        $checkParameters.SkipBuildCheck = $true
    }

    $result = Test-ApiDeployment @checkParameters
}
catch {
    # The check could not run (no smoke key or API key, a smoke key that is not a full key, an API key that is not an AccessKey,
    # anything unexpected): a failed result still goes to -ResultPath, so the job summary says why. The module's messages
    # never hold the API key; it is taken out here once more in case an unexpected one does.
    $failure = $_
    $message = Hide-SmokeApiKey -Text $failure.Exception.Message -Key $SmokeApiKey
    if ($ResultPath) {
        $failed = [pscustomobject]@{
            Passed         = $false
            ExpectedCommit = if ($ExpectedCommit) { $ExpectedCommit.ToLowerInvariant() } else { $null }
            RunningCommit  = $null
            BuiltAt        = $null
            Release        = $null
            StartedAt      = $startedAt.ToString('o')
            FinishedAt     = [datetimeoffset]::UtcNow.ToString('o')
            Checks         = [object[]] @([pscustomobject]@{ Name = 'Check'; Passed = $false; Detail = "The check could not run: $message" })
        }

        try {
            Write-ResultFile -Result $failed -Path $ResultPath
        }
        catch {
            Write-Warning "The failed result could not be written to ${ResultPath}: $($_.Exception.Message)"
        }
    }

    if ($message -cne $failure.Exception.Message) {
        throw $message
    }

    throw $failure
}
finally {
    if ($ownsKey) {
        $SmokeApiKey.Dispose()
    }
}

foreach ($check in $result.Checks) {
    $label = if ($null -eq $check.Passed) {
        if ("$($check.Detail)".StartsWith('Skipped')) { 'SKIPPED' } else { 'NOT RUN' }
    }
    elseif ($check.Passed) { 'PASSED' } else { 'FAILED' }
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
    Write-ResultFile -Result $result -Path $ResultPath
}

$subject = if ($result.ExpectedCommit) { $result.ExpectedCommit } else { $BaseUrl }
if (-not $result.Passed) {
    $failed = @($result.Checks | Where-Object { $_.Passed -eq $false })[0]
    throw "The check of $subject failed: $($failed.Name): $($failed.Detail)"
}

if ($SkipBuildCheck) {
    Write-Host "Passed: $BaseUrl answers and reads the smoke secret; the commit of its build was not checked (-SkipBuildCheck)."
}
else {
    Write-Host "Passed: production runs $($result.ExpectedCommit) and it works."
}
