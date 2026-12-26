#Requires -Version 7.4
<#
.SYNOPSIS
    Load test (424-244), steps 3-4: the test data in loadtest.perf (view main), the two machines and their keys in
    the vault.

.DESCRIPTION
    Runs as you (the Owner of the test organization) through sform and Az PowerShell, and writes only to the project
    loadtest.perf and to the two vault secrets of the load test:

    1. checks that sform is signed in and that the project loadtest.perf exists (create it once in the admin UI: a new
       organization loadtest with the project perf; sform account points create does the same interactively);
    2. imports data/ into the view main (sform story import: 520 annotations and 50 configurations; the view is created
       by the first write) and the 75 key/value pairs (sform story kv import data/key-values.json: Public and Standard,
       dummy values). The Standard secrets need a recent sign-in (step-up): sign in again first when the session is
       older than 10 minutes;
    3. unless -WithholdSecrets, makes sure that the project gives its secrets to every machine whose scopes allow it
       (--secrets-for any, the default of a new project; an older one may still limit them to machines with a
       certificate), so that S2 resolves the Standard secrets like a machine allowed to: the expensive path with the
       key unwrap, the decryption, the audit trail and the usage meters. With -WithholdSecrets the reader gets no
       Secrets.Read and the resolved reads leave the secrets unbound;
    4. creates two API-key machines, loadtest-reader (AnnotationRead, ConfigurationRead and SecretsRead) and
       loadtest-writer (AnnotationRead/Write, ConfigurationRead/Write), and writes each key into the vault as
       loadtest-reader-key and loadtest-writer-key. The key is read from sform's output in memory and handed to
       Set-AzKeyVaultSecret as a SecureString: it never reaches the screen, a file or a command line. The machine ids
       (not secret) go to load-tests/.state/machines.json for the cleanup.

    Steps 1-3 are safe to run again (the imports overwrite with the same documents). Step 4 is skipped while
    .state/machines.json lists both machines; -RecreateMachines deletes those two and creates new ones (and new keys).

    Then run New-LoadTestResource.ps1 (again), which gives the load testing identity access to the two secrets.

.EXAMPLE
    Connect-AzAccount -Subscription prod-42fornet-sub   # once, for Set-AzKeyVaultSecret
    ./load-tests/scripts/Initialize-LoadTestData.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch] $WithholdSecrets,
    [switch] $RecreateMachines,
    [switch] $SkipImport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Import-Module (Join-Path $PSScriptRoot 'LoadTest.Common.psm1') -Force
$names = Get-LoadTestName
$project = $names.Project
$view = $names.View
Assert-LoadTestProject -ProjectKey $project

$folder = Get-LoadTestFolder
$data = Join-Path $folder 'data'
$statePath = Get-LoadTestStatePath

if (-not (Get-Command sform -ErrorAction SilentlyContinue)) {
    throw 'sform is not on the PATH (dotnet tool install -g 42.Platform.Cli, or a build of src/Platform/Cli).'
}

# 1. the project exists and sform reaches it
try {
    sform project settings -p $project --format json | Out-Null
}
catch {
    throw "sform can't read the project $project. Sign in (sform login) and create the organization loadtest with the project perf in the admin UI first. $($_.Exception.Message)"
}
Write-Host "The project $project exists."

# 2. the data set
if (-not $SkipImport) {
    if ($PSCmdlet.ShouldProcess("$project/$view", "sform story import $data")) {
        sform story import $data -p $project -v $view
    }

    if ($PSCmdlet.ShouldProcess("$project/$view", 'sform story kv import data/key-values.json')) {
        sform story kv import (Join-Path $data 'key-values.json') -p $project -v $view -y
    }
}

# 3. secrets for API-key machines, in the test project only
if (-not $WithholdSecrets -and $PSCmdlet.ShouldProcess($project, 'sform story kv policy set --secrets-for any')) {
    sform story kv policy set --secrets-for any -p $project
}

# 4. the machines and their keys
$state = if (Test-Path $statePath) { Get-Content $statePath -Raw | ConvertFrom-Json -AsHashtable } else { @{} }

if ($state.ContainsKey('reader') -and $state.ContainsKey('writer') -and -not $RecreateMachines) {
    Write-Host "The machines exist ($statePath): reader $($state.reader), writer $($state.writer). -RecreateMachines makes new ones."
    return
}

if (-not (Get-Module -ListAvailable Az.KeyVault)) {
    throw 'Az.KeyVault is missing: Install-Module Az.Accounts, Az.KeyVault -Scope CurrentUser.'
}
$context = Get-AzContext
if (-not $context -or $context.Subscription.Name -ne $names.Subscription) {
    throw "Az PowerShell is not signed in to $($names.Subscription): Connect-AzAccount -Subscription $($names.Subscription)."
}

if ($RecreateMachines) {
    foreach ($role in 'reader', 'writer') {
        if ($state.ContainsKey($role) -and $PSCmdlet.ShouldProcess($state[$role], "sform account machine delete ($role)")) {
            sform account machine delete $state[$role] -p $project
            $state.Remove($role)
        }
    }
}

function New-LoadTestMachine {
    [CmdletBinding(SupportsShouldProcess)]
    param([string] $Role, [string[]] $ScopeArguments, [string] $SecretName)

    if (-not $PSCmdlet.ShouldProcess($project, "sform account machine create ($Role), key into $($names.KeyVault)/$SecretName")) {
        return
    }

    # The output holds the key: it stays in this function's variables, is never written out, and is dropped at the end.
    $output = (sform account machine create -p $project -k ApiKey @ScopeArguments 2>&1 | Out-String) | ConvertTo-PlainText
    $id = [regex]::Match($output, '"Id"\s*:\s*"(?<value>[^"]+)"').Groups['value'].Value
    $key = [regex]::Match($output, '"AccessKey"\s*:\s*"(?<value>[^"]+)"').Groups['value'].Value
    $output = $null

    if (-not $id -or -not $key) {
        throw "sform account machine create ($Role) printed no Id or AccessKey; check the machine in the admin UI and delete it."
    }

    $secure = [securestring]::new()
    foreach ($character in $key.ToCharArray()) {
        $secure.AppendChar($character)
    }
    $secure.MakeReadOnly()
    $key = $null

    Set-AzKeyVaultSecret -VaultName $names.KeyVault -Name $SecretName -SecretValue $secure -ContentType 'text/plain' `
        -Tag @{ purpose = 'load-test'; machine = $id } | Out-Null
    $secure.Dispose()

    $state[$Role] = $id
    $state | ConvertTo-Json | Set-Content -Path $statePath -Encoding utf8NoBOM
    Write-Host "Machine $Role $id created; its key is in $($names.KeyVault)/$SecretName."
}

$readerScopes = if ($WithholdSecrets) { @('-r') } else { @('-r', '--scope', 'secrets-read') }
if (-not $state.ContainsKey('reader')) {
    New-LoadTestMachine -Role 'reader' -ScopeArguments $readerScopes -SecretName $names.ReaderSecret
}
if (-not $state.ContainsKey('writer')) {
    New-LoadTestMachine -Role 'writer' -ScopeArguments @('-w') -SecretName $names.WriterSecret
}

Write-Host ''
Write-Host 'Next: ./load-tests/scripts/New-LoadTestResource.ps1 (again), which gives the load testing identity the two secrets.'
