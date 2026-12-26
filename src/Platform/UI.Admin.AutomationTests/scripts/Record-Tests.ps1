#Requires -Version 7.2
<#
.SYNOPSIS
    Records the admin UI's tests as narrated videos and publishes them to their cases (Testiny, the suite's case system).

.DESCRIPTION
    The recording routine of docs/Platform/UI.Admin.AutomationTests/automation-tests.md ("Record a test"). It runs these
    steps:

    1. Checks: when publishing, the working tree is clean and the commit is pushed.
    2. Selects the tests (the explicit test RecordingSelectionUpdate, see RecordingSelector), which also writes what the
       run needs (recording-needs.json): the case system (Reporting:CaseSystem of the recording profile; by default the
       one configured system that reads cases, Testiny) and its project, the systems that publish the recordings, and the
       recording store (Recording:Store) when one is configured. The selections:
       - Changed (the default): the tests the work since the merge base with -Base changed (a test, a variant of the
         JSON models or its model), and the tests that use changed code: a page object or a helper of
         UI.Admin.Automation, or a step of Automation.Shared, that they reach (their recordings may show the code as it
         was). The list says how many of each, and the changed code that no recorded test uses; -DirectOnly leaves out
         the tests that only use changed code, which the pipeline Platform.UI.Admin.Recordings records after the merge;
       - All, Cases (-Cases, ids of the case system, e.g. Testiny's 2 or TC-2) or Area (-Area, a folder of Tests/).
    3. Checks what the case system and the systems that publish need:
       - Testiny: the API key, from UITESTS_Reporting__Testiny__ApiKey or Reporting:Testiny:ApiKey of the project's user
         secrets. Publishing to Testiny needs it; a preview uses it when it is there, for the cases' expected results,
         titles and links.
       - A recording store, when publishing: a folder that can be written (Recording:Store:Folder:Path, mounted into the
         tests' container), or an Azure Blob container that signs in with the Azure identity (no SAS and no connection
         string): az account show must succeed, and the run must be -InImage, as the tests' container does not have
         this machine's sign-in.
    4. Builds the tests for Linux.
    5. Serves the admin UI's e2e mock build and runs the selected tests against it in Playwright's Linux images (the same
       Chromium and fonts as CI): the profile mock,recording, plus mobile for the [PhoneOnly] tests. The UI is built
       from the working tree, and the tests' container shares its network, so the UI is on 127.0.0.1:4174, where its
       service worker (MSW) runs.
    6. Each recording of a test that passed gets its QA review (review.json): the checks of each case step, and Claude's
       verdict with the evidence and the gaps when the key is at hand (UITESTS_Recording__Review__Anthropic__ApiKey, or
       Recording:Review:Anthropic:ApiKey of the project's user secrets; without it the reviews have the checks only).
    7. Each recording of a test that passed goes to its case in each system that publishes, with its review
       (Recording:Publish). Then the output model (output.json) of each test that passed is compared with its base (the
       explicit test OutputDiffUpdate, see OutputDiffReport): the newest published set of its case and variant in the
       history of the commit where the branch starts (git merge-base with -Base), read through the case system with the
       key of the user secrets or the caller's variable (without a key every test is not compared). Before it the script
       fetches the heads of the remote's pull requests into refs/output-diff/pull/ of this clone, so git knows the
       commits of the merged ones. The script prints a Markdown table of the cases (one row per test, variant and case),
       with each review's verdict and each output's change, the notes of the outputs (why one was not compared, or what
       is doubtful about its base), the gaps the reviews found, and the changes of the output, for the pull request's
       description. In the Output column the change of a published recording is a link to its comparison with the base in
       the recording player (https://42for.net/tools/recording-player/, which names the command of the helper that opens
       it); without a base, such as "new", the player chooses the two recordings. A preview, a failed test and one that
       was not published have no link. The script exits non-zero when a selected test did not pass or a recording was not
       published; the output diff never fails it.

    -Preview records without publishing (uncommitted work allowed). -NoContainer runs on this machine against a mock UI
    on 127.0.0.1:4174 (npm run build:e2e and vite preview, or the CI job's): a preview only, never published.
    -InImage is for a run that is already inside the Playwright image with that mock UI, such as the pipeline
    Platform.UI.Admin.Recordings.yml; it publishes. -PullRequest names the pull request the recordings are of, in their
    timeline.json; by default the open pull request of the branch, when the GitHub CLI (gh) knows one.

    Settings: every UITESTS_* variable of the caller reaches the tests (also in the container), unless the script sets it
    itself; e.g. UITESTS_Recording__ChapterCards=false records the videos without the step cards. The container has no
    user secrets: the script passes on the Testiny and Claude keys, and the Recording:Store settings, of the project's
    user secrets. OUTPUT_DIFF_BASE, the artifacts folder of an earlier run (e.g. .recordings/<time>/artifacts), is the
    base of the output diff in place of the published sets: no case system, commit or network (and no fetch).

.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview
.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1
.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Selection Cases -Cases 2,18
.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -DirectOnly
#>
[CmdletBinding()]
param(
    [ValidateSet('Changed', 'All', 'Cases', 'Area')]
    [string] $Selection = 'Changed',
    [string] $Base = 'origin/main',
    [string[]] $Cases = @(),
    [string] $Area,
    [switch] $Preview,
    [switch] $NoContainer,
    [switch] $InImage,
    [int] $MaxTests = 25,
    [switch] $Force,
    [switch] $DirectOnly,
    [string] $PullRequest
)

$ErrorActionPreference = 'Stop'
# Native commands report through $LASTEXITCODE, checked where a failure matters.
$PSNativeCommandUseErrorActionPreference = $false

function Assert-Success([string] $What) {
    if ($LASTEXITCODE -ne 0) {
        throw "$What failed ($LASTEXITCODE)."
    }
}

$PlaywrightVersion = '1.63.0'
$DotnetImage = "mcr.microsoft.com/playwright/dotnet:v$PlaywrightVersion-noble"
$NodeImage = "mcr.microsoft.com/playwright:v$PlaywrightVersion-noble"
$MockUrl = 'http://127.0.0.1:4174'
$Assembly = '42.Platform.UI.Admin.AutomationTests.dll'

# The cells of the Output column with their links; loaded here, so a run does not end without its report.
Import-Module (Join-Path $PSScriptRoot 'RecordingLinks.psm1') -Force

$repository = (git rev-parse --show-toplevel).Trim()
$project = Join-Path $repository 'src/Platform/UI.Admin.AutomationTests/src'
# Ignored by git (.gitignore), so a run does not make the working tree dirty.
$run = Join-Path $repository ".recordings/$(Get-Date -Format 'yyyyMMdd-HHmmss')"

$publish = -not $Preview
if ($NoContainer -and -not $InImage -and $publish) {
    Write-Warning 'A run outside the Playwright image (-NoContainer) records a preview only: it does not publish.'
    $publish = $false
}

# The caller's settings for the tests (UITESTS_*), passed on to the container.
$callerSettings = @(Get-ChildItem Env: | Where-Object { $_.Name -like 'UITESTS_*' } | ForEach-Object Name)

$commit = (git rev-parse HEAD).Trim()
$branch = (git rev-parse --abbrev-ref HEAD).Trim()
if (-not $PullRequest -and (Get-Command gh -ErrorAction SilentlyContinue)) {
    $PullRequest = gh pr view --json number --jq .number 2>$null
    if ($LASTEXITCODE -ne 0) { $PullRequest = $null }
}

# The caller's values of the variables the script sets, put back as they were when it ends (also after an early exit),
# so a run in the caller's own session leaves its environment unchanged.
$scriptVariables = @(
    'UITESTS_PROFILE', 'UITESTS_Target__BaseUrl', 'UITESTS_Reporting__Testiny__ApiKey', 'UITESTS_Recording__Publish',
    'UITESTS_Recording__Commit', 'UITESTS_Recording__Branch', 'UITESTS_Recording__PullRequest', 'UITESTS_Recording__Tests',
    'UITESTS_Execution__ArtifactsPath', 'UITESTS_Recording__Review__Anthropic__ApiKey', 'UITESTS_Recording__Store__Folder__Path',
    'RECORDING_SELECTION', 'RECORDING_BASE', 'RECORDING_CASES', 'RECORDING_AREA', 'RECORDING_OUTPUT', 'RECORDING_NEEDS',
    'OUTPUT_DIFF_ARTIFACTS', 'OUTPUT_DIFF_HEAD', 'OUTPUT_DIFF_OUTPUT', 'OUTPUT_DIFF_SINCE', 'OUTPUT_DIFF_BASE', 'GIT_TERMINAL_PROMPT')
$callerEnvironment = @{}
foreach ($name in $scriptVariables) { $callerEnvironment[$name] = [Environment]::GetEnvironmentVariable($name) }

# A variable the caller did not have is removed: PowerShell passes $null to SetEnvironmentVariable as an empty text,
# which leaves the variable set, and an empty UITESTS_* variable is a setting that hides the user secrets' value (the
# output diff reads the Testiny key there).
function Restore-CallerEnvironment([string[]] $Names = $scriptVariables) {
    foreach ($name in $Names) {
        if ($null -eq $callerEnvironment[$name]) {
            Remove-Item "Env:$name" -ErrorAction SilentlyContinue
        }
        else {
            [Environment]::SetEnvironmentVariable($name, $callerEnvironment[$name])
        }
    }
}

# The project's user secrets as "key = value" lines, read when the script first needs one.
$script:userSecrets = $null
function Get-UserSecretList {
    if ($null -eq $script:userSecrets) {
        $script:userSecrets = @(dotnet user-secrets list --project $project 2>$null)
    }

    return $script:userSecrets
}

function Get-UserSecret([string] $Key) {
    $prefix = "$Key = "
    $line = Get-UserSecretList | Where-Object { $_.StartsWith($prefix) } | Select-Object -First 1
    if ($line) { return $line.Substring($prefix.Length).Trim() }
    return $null
}

# 1. Checks
if ($publish) {
    # A job of the pipeline (-InImage) records the commit it checked out; its builds may touch generated files.
    if (-not $InImage -and (git status --porcelain)) {
        throw 'Commit the work first: a published recording names its commit, which must hold the test as it was recorded.'
    }

    if (-not (git branch -r --contains $commit)) {
        throw "Push $branch first: a published recording names its commit, which must be one anyone can open."
    }
}

New-Item -ItemType Directory -Force -Path $run | Out-Null

# 2. Selection, from the sources of the working tree, and what the run needs, from the settings of the recording
#    profile (the explicit test needs no target)
Write-Host "Selecting the tests ($Selection)…"
dotnet build $project -c Release -nologo -v q | Out-Host
Assert-Success 'Building the tests'
$selectionFile = Join-Path $run 'recording-selection.json'
$needsFile = Join-Path $run 'recording-needs.json'
$env:RECORDING_SELECTION = $Selection
$env:RECORDING_BASE = $Base
$env:RECORDING_CASES = $Cases -join ','
$env:RECORDING_AREA = $Area
$env:RECORDING_OUTPUT = $selectionFile
$env:RECORDING_NEEDS = $needsFile
try {
    Remove-Item Env:UITESTS_PROFILE -ErrorAction SilentlyContinue
    # Its output only when it fails, e.g. for a case system the settings do not name clearly (Reporting:CaseSystem).
    $selectionOutput = dotnet run --no-build -c Release --project $project -- --treenode-filter '/*/*/RecordingSelectionUpdate/*' --results-directory (Join-Path $run 'selection') 2>&1
    if ($LASTEXITCODE -ne 0) { $selectionOutput | Out-Host }
    Assert-Success 'Selecting the tests'
}
finally {
    Restore-CallerEnvironment @('UITESTS_PROFILE', 'RECORDING_SELECTION', 'RECORDING_BASE', 'RECORDING_CASES', 'RECORDING_AREA', 'RECORDING_OUTPUT', 'RECORDING_NEEDS')
}

# 3. What the case system and the systems that publish need
$needs = Get-Content $needsFile -Raw | ConvertFrom-Json
$publishers = @($needs.publishers)
$store = $needs.store
Write-Host "Case system: $($needs.caseSystem); publishing to: $(if ($publishers) { $publishers -join ', ' } else { 'no system' })$(if ($store) { "; recording store: $($store.kind)" })."

# The selection: the tests (shared: one that only uses changed code), and the changed declarations no test with a case
# reaches (unused, of Changed). -DirectOnly leaves out the shared tests before the count, also in the file that
# Recording:Tests reads; -Depth 5 keeps each entry's cases an array. (Not $selection: names ignore case, so it would be
# -Selection.)
$selectionData = Get-Content $selectionFile -Raw | ConvertFrom-Json
$selected = @($selectionData.tests)
$unused = @($selectionData.unused | Where-Object { $_ })
$leftOut = 0
if ($DirectOnly) {
    $leftOut = @($selected | Where-Object { $_.shared }).Count
    $selected = @($selected | Where-Object { -not $_.shared })
    if ($leftOut -gt 0) {
        $selectionData.tests = [object[]] $selected
        $selectionData | ConvertTo-Json -Depth 5 | Set-Content -Path $selectionFile
    }
}

# "Class.Method", or "Class.Method(variant)" for a variant of the JSON models.
function Get-TestName($Entry) {
    if ($Entry.variant) { return "$($Entry.test)($($Entry.variant))" }
    return $Entry.test
}

# The changed declarations that no recorded test uses: at most 20, then the number of the others.
function Write-Unused {
    if ($unused.Count -eq 0) { return }
    $more = if ($unused.Count -gt 20) { ", and $($unused.Count - 20) more" } else { '' }
    Write-Host "Changed, but no recorded test uses: $(($unused | Select-Object -First 20) -join ', ')$more."
}

# Nothing to record needs no key, store or sign-in.
if ($selected.Count -eq 0) {
    Write-Unused
    Write-Host "No test to record.$(if ($leftOut -gt 0) { " -DirectOnly left out $leftOut test(s) that only use changed code." })"
    exit 0
}

# The Testiny key: publishing to Testiny needs it; a preview uses it when it is at hand, for the cases' expected
# results, titles and links.
$testinyKey = $env:UITESTS_Reporting__Testiny__ApiKey
$testinyPublishes = $publishers -contains 'Testiny'
if (-not $testinyKey -and ($testinyPublishes -or $needs.caseSystem -eq 'Testiny')) {
    $testinyKey = Get-UserSecret 'Reporting:Testiny:ApiKey'
    if (-not $testinyKey -and $publish -and $testinyPublishes) {
        throw 'No Testiny API key: set Reporting:Testiny:ApiKey in the user secrets of the project or UITESTS_Reporting__Testiny__ApiKey.'
    }
    elseif (-not $testinyKey) {
        Write-Warning "No Testiny API key: the $(if ($publish) { 'recordings show' } else { 'preview shows' }) no expected results."
    }
}

# The recording store, where a publisher such as the repository provider's puts the sets: it must take them before the
# tests record.
$storeFolder = $null
if ($publish -and $store) {
    switch ($store.kind) {
        'Folder' {
            if (-not $store.path) {
                throw 'The recording store is a folder without a path: set Recording:Store:Folder:Path.'
            }

            $storeFolder = $store.path
            try {
                New-Item -ItemType Directory -Force -Path $storeFolder -ErrorAction Stop | Out-Null
                $probe = Join-Path $storeFolder ".write-check-$PID"
                Set-Content -Path $probe -Value '' -ErrorAction Stop
                Remove-Item -Path $probe -Force -ErrorAction Stop
            }
            catch {
                throw "The recording store's folder $storeFolder (Recording:Store:Folder:Path) cannot be written: $($_.Exception.Message)"
            }
        }
        'AzureBlob' {
            if ($store.azureSignIn) {
                if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
                    throw "The recording store $($store.location) signs in with the Azure identity: install the Azure CLI and sign in (az login), or give the store a SAS or a connection string."
                }

                az account show --output none 2>$null
                if ($LASTEXITCODE -ne 0) {
                    throw "Sign in to Azure first (az login): the recording store $($store.location) signs in with the Azure identity, which needs Storage Blob Data Contributor on its container."
                }

                if (-not $InImage) {
                    throw "The tests record in a container, which does not have this machine's Azure sign-in: give the store $($store.location) a SAS (Recording:Store:AzureBlob:ContainerUrl) or a connection string (Recording:Store:AzureBlob:ConnectionString), or record with -InImage where the image is signed in."
                }
            }
        }
    }
}

# The Claude key of the QA reviews: optional; without it the reviews have the checks only.
$anthropicKey = $env:UITESTS_Recording__Review__Anthropic__ApiKey
if (-not $anthropicKey) {
    $anthropicKey = Get-UserSecret 'Recording:Review:Anthropic:ApiKey'
    if (-not $anthropicKey) {
        Write-Warning 'No Claude API key (Recording:Review:Anthropic:ApiKey): the QA reviews have the checks only.'
    }
}

# Of Changed: the tests that changed (a test, its class or its model) and those that only use changed code.
$directCount = @($selected | Where-Object { -not $_.shared }).Count
$sharedCount = $selected.Count - $directCount
$groups = if ($Selection -eq 'Changed') { ": $directCount changed, $sharedCount use changed code" } else { '' }
Write-Host "$($selected.Count) test(s) to record$groups$(if ($groups) { '.' } else { ':' })"
$selected | ForEach-Object { Write-Host "  $(Get-TestName $_) (case $($_.cases -join ', '))$(if ($_.phone) { ', phone' }): $($_.reason)" }
Write-Unused
if ($selected.Count -gt $MaxTests -and -not $Force) {
    if ($Selection -ne 'Changed') {
        throw "$($selected.Count) tests are more than -MaxTests $MaxTests; record them with -Force, or narrow the selection (-Selection Cases or Area)."
    }

    # -DirectOnly helps when both groups have tests and the changed ones fit.
    $hint = if ($directCount -gt 0 -and $sharedCount -gt 0 -and $directCount -le $MaxTests) {
        "Record the $directCount with -DirectOnly, all of them with -Force, or others with -Selection Cases or Area."
    }
    else {
        'Record them with -Force, or narrow the selection (-Selection Cases or Area).'
    }
    throw "$($selected.Count) tests are more than -MaxTests ${MaxTests}: $directCount changed, $sharedCount use changed code. $hint"
}

# 4. and 5. Build for Linux, serve the mock UI, run the tests per layout
$layouts = @(
    @{ Name = 'desktop'; Phone = $false; Profiles = 'mock,recording' },
    @{ Name = 'phone'; Phone = $true; Profiles = 'mock,mobile,recording' }
) | Where-Object { $layout = $_; @($selected | Where-Object { [bool] $_.phone -eq $layout.Phone }).Count -gt 0 }

$settings = @{
    UITESTS_Target__BaseUrl          = $MockUrl
    UITESTS_Recording__Publish       = if ($publish) { 'true' } else { 'false' }
    UITESTS_Recording__Commit        = $commit
    UITESTS_Recording__Branch        = $branch
    UITESTS_Recording__PullRequest   = $PullRequest
    UITESTS_Reporting__Testiny__ApiKey = $testinyKey
}
if ($anthropicKey) {
    $settings['UITESTS_Recording__Review__Anthropic__ApiKey'] = $anthropicKey
}

# The tests' container: the folder store mounted at /store, and the store's settings of the user secrets, which the
# container does not have (unless the caller sets them).
$containerMounts = @()
if (-not ($InImage -or $NoContainer)) {
    if ($storeFolder) {
        $containerMounts += @('-v', "${storeFolder}:/store")
        $settings['UITESTS_Recording__Store__Folder__Path'] = '/store'
    }

    if ($store) {
        foreach ($line in @(Get-UserSecretList | Where-Object { $_.StartsWith('Recording:Store:') })) {
            $key, $value = $line -split ' = ', 2
            $name = 'UITESTS_' + ($key.Trim() -replace ':', '__')
            if ($settings.ContainsKey($name) -or [Environment]::GetEnvironmentVariable($name)) { continue }
            $callerEnvironment[$name] = $null
            $scriptVariables += $name
            $settings[$name] = $value.Trim()
        }
    }
}

$failed = $false
$uiContainer = $null
try {
    if ($InImage -or $NoContainer) {
        try {
            Invoke-WebRequest -Uri $MockUrl -UseBasicParsing -TimeoutSec 5 | Out-Null
        }
        catch {
            throw "No mock UI answers at $MockUrl. Serve the e2e build (cd src/Platform/ui.admin/src; npm run build:e2e; npx vite preview --host 127.0.0.1 --port 4174) or leave out -NoContainer."
        }

        foreach ($layout in $layouts) {
            Write-Host "Recording on the $($layout.Name) layout…"
            $environment = $settings + @{
                UITESTS_PROFILE                 = $layout.Profiles
                UITESTS_Recording__Tests        = $selectionFile
                UITESTS_Execution__ArtifactsPath = Join-Path $run 'artifacts'
            }
            foreach ($pair in $environment.GetEnumerator()) { Set-Item "Env:$($pair.Key)" $pair.Value }
            dotnet run --no-build -c Release --project $project -- --results-directory (Join-Path $run "results-$($layout.Name)") | Out-Host
            if ($LASTEXITCODE -ne 0) { $failed = $true }
        }
    }
    else {
        $app = Join-Path $run 'app'
        Write-Host 'Building the tests for Linux…'
        dotnet build $project -c Release -nologo -v q -p:PlaywrightPlatform=linux-x64 -o $app | Out-Host
        Assert-Success 'Building the tests for Linux'

        $uiContainer = "recording-ui-$PID"
        $ui = 'src/Platform/ui.admin/src'
        $sdk = 'src/Platform/Storyteller/sdk.typescript/src'
        $serve = @(
            'set -e',
            "tar -C /repo --exclude=node_modules --exclude=dist --exclude=test-results --exclude=obj --exclude=bin -cf - $sdk $ui | tar -C /work -xf -",
            "cd /work/$sdk && npx -y npm@11 ci --no-audit --no-fund --loglevel=error && npm run build --silent",
            "cd /work/$ui && npx -y npm@11 ci --no-audit --no-fund --loglevel=error && VITE_MOCK_DATASET=default npm run build:e2e --silent",
            'npx vite preview --host 127.0.0.1 --port 4174 --strictPort'
        ) -join "`n"
        Write-Host 'Building and serving the mock UI in its container…'
        docker run -d --name $uiContainer --ipc=host -v "${repository}:/repo:ro" -v recording-npm-cache:/root/.npm -w /work $NodeImage bash -c $serve | Out-Null
        Assert-Success 'Starting the container of the mock UI (is Docker running?)'

        $ready = $false
        foreach ($attempt in 1..600) {
            docker exec $uiContainer node -e "fetch('$MockUrl').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))" 2>$null
            if ($LASTEXITCODE -eq 0) { $ready = $true; break }
            if ((docker inspect -f '{{.State.Running}}' $uiContainer) -ne 'true') { break }
            Start-Sleep -Seconds 1
        }

        if (-not $ready) {
            docker logs --tail 60 $uiContainer | Out-Host
            throw 'The mock UI did not start in its container.'
        }

        foreach ($layout in $layouts) {
            Write-Host "Recording on the $($layout.Name) layout…"
            $arguments = @('run', '--rm', '--ipc=host', "--network=container:$uiContainer", '-v', "${app}:/app:ro", '-v', "${run}:/out") + $containerMounts + @('-w', '/app')
            $environment = $settings + @{
                UITESTS_PROFILE                 = $layout.Profiles
                UITESTS_Recording__Tests        = '/out/recording-selection.json'
                UITESTS_Execution__ArtifactsPath = '/out/artifacts'
            }
            foreach ($pair in $environment.GetEnumerator()) {
                Set-Item "Env:$($pair.Key)" $pair.Value
                $arguments += @('-e', $pair.Key)
            }

            foreach ($name in $callerSettings | Where-Object { -not $environment.ContainsKey($_) }) {
                $arguments += @('-e', $name)
            }

            $arguments += @($DotnetImage, 'dotnet', "/app/$Assembly", '--results-directory', "/out/results-$($layout.Name)")
            docker @arguments | Out-Host
            if ($LASTEXITCODE -ne 0) { $failed = $true }
        }
    }
}
finally {
    Restore-CallerEnvironment

    if ($uiContainer) {
        docker rm -f $uiContainer 2>$null | Out-Null
    }
}

# 7. The output diff and the report. The output diff runs on this machine, where git is: the explicit test
#    OutputDiffUpdate compares the output.json of each test that passed with its base, and writes output-diff.json and
#    output-diff.md into the run's folder. The run's key is gone here, so it reads the case system with the key of the
#    user secrets, or the caller's variable. The recording profile, as the selection; without a target no session
#    starts. It never fails the run, so the report says when the outputs were not compared. Then the report: the published
#    cases with their reviews and outputs, what did not pass or was not published, the notes of the outputs, the gaps, and
#    the changes of the output.
$diffFile = Join-Path $run 'output-diff.json'
$diffMarkdown = Join-Path $run 'output-diff.md'

# The commits of merged pull requests: a merge rebases them and deletes the branch, so a clone does not have the commits
# their recordings name, and the diff would pass over these sets for an older one. The remote keeps each pull request's
# last head (not the commits a force push replaced), and the refs stay in this clone. They are in a namespace of their
# own: below refs/remotes they would count as pushed branches in the check of step 1 (git branch -r --contains). Not
# needed with OUTPUT_DIFF_BASE, which reads no history. A failure, such as no remote origin or no network, is a warning.
if ([string]::IsNullOrWhiteSpace($env:OUTPUT_DIFF_BASE)) {
    Write-Host 'Fetching the heads of the pull requests, for the commits of the recordings…'
    try {
        # The repository is public, so git never has to ask for a user here.
        $env:GIT_TERMINAL_PROMPT = '0'
        $fetchOutput = git fetch --no-tags --quiet origin '+refs/pull/*/head:refs/output-diff/pull/*' 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "git fetch ended with $($LASTEXITCODE): $($fetchOutput -join ' ')"
        }
    }
    catch {
        Write-Warning "The heads of the pull requests were not fetched, so the base of an output may be older than it should be: $($_.Exception.Message)"
    }
    finally {
        Restore-CallerEnvironment @('GIT_TERMINAL_PROMPT')
    }
}

Write-Host 'Comparing the outputs with their base…'
# Why the outputs were not compared; empty when they were.
$diffFailure = ''
try {
    # The commit where the branch starts, so a second recording of a pull request is still compared with what was
    # there before it; left out when git does not know -Base.
    $since = git merge-base $Base HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $since) {
        $env:OUTPUT_DIFF_SINCE = "$since".Trim()
    }
    else {
        Remove-Item Env:OUTPUT_DIFF_SINCE -ErrorAction SilentlyContinue
    }

    $env:OUTPUT_DIFF_ARTIFACTS = Join-Path $run 'artifacts'
    $env:OUTPUT_DIFF_HEAD = $commit
    $env:OUTPUT_DIFF_OUTPUT = $run
    Remove-Item Env:UITESTS_PROFILE -ErrorAction SilentlyContinue
    Remove-Item Env:UITESTS_Target__BaseUrl -ErrorAction SilentlyContinue
    $diffOutput = dotnet run --no-build -c Release --project $project -- --treenode-filter '/*/*/OutputDiffUpdate/*' --results-directory (Join-Path $run 'output-diff') 2>&1
    if ($LASTEXITCODE -ne 0) {
        $diffFailure = "OutputDiffUpdate ended with $LASTEXITCODE."
        $diffOutput | Out-Host
    }
}
catch {
    $diffFailure = $_.Exception.Message
}
finally {
    Restore-CallerEnvironment @('UITESTS_PROFILE', 'UITESTS_Target__BaseUrl', 'OUTPUT_DIFF_ARTIFACTS', 'OUTPUT_DIFF_HEAD', 'OUTPUT_DIFF_OUTPUT', 'OUTPUT_DIFF_SINCE', 'OUTPUT_DIFF_BASE')
}

# The output diff's tests (test, variant, case, status, changes, older, newer, note); none when the file is missing or
# cannot be read.
$outputs = @()
if (Test-Path $diffFile) {
    try {
        $outputs = @((Get-Content $diffFile -Raw | ConvertFrom-Json).tests | Where-Object { $_ })
    }
    catch {
        if (-not $diffFailure) { $diffFailure = "output-diff.json cannot be read: $($_.Exception.Message)" }
    }
}
elseif (-not $diffFailure) {
    $diffFailure = 'OutputDiffUpdate wrote no output-diff.json.'
}

if ($diffFailure) {
    Write-Warning "The outputs were not compared: $diffFailure"
    if ($env:GITHUB_ACTIONS -eq 'true') {
        Write-Host "::warning::The outputs were not compared: $($diffFailure -replace '\s+', ' ')"
    }
}

$results = Get-ChildItem -Path (Join-Path $run 'artifacts') -Filter 'results.jsonl' -Recurse -ErrorAction SilentlyContinue |
    ForEach-Object { Get-Content $_.FullName } | ForEach-Object { $_ | ConvertFrom-Json } | Where-Object { $_.kind -eq 'result' }
$published = Get-ChildItem -Path (Join-Path $run 'artifacts') -Filter 'recordings.jsonl' -Recurse -ErrorAction SilentlyContinue |
    ForEach-Object { Get-Content $_.FullName } | ForEach-Object { $_ | ConvertFrom-Json }
$reviews = Get-ChildItem -Path (Join-Path $run 'artifacts') -Filter 'reviews.jsonl' -Recurse -ErrorAction SilentlyContinue |
    ForEach-Object { Get-Content $_.FullName } | ForEach-Object { $_ | ConvertFrom-Json }

# A review's cell: "covered", "3/5 backed · 2 gaps", or "not reviewed"; "(checks only)" when no model judged the steps.
function Format-Review($review) {
    if (-not $review) { return '' }
    $counts = $review.counts
    $backed = [int] $counts.covered + [int] $counts.noExpectation
    $gaps = [int] $counts.partial + [int] $counts.uncovered + [int] $counts.notNarrated
    $text = switch ($review.verdict) {
        'covered' { 'covered' }
        'gaps' { "$backed/$($counts.steps) backed · $gaps gap$(if ($gaps -ne 1) { 's' })" }
        default { 'not reviewed' }
    }
    if (-not $review.reviewer) { $text += ' (checks only)' }
    return $text
}

# A note in a code span on one line, at most 300 characters: the message of an exception may hold anything.
function Format-Note([string] $Note) {
    $text = ($Note -replace '\s+', ' ' -replace '`', "'").Trim()
    if ($text.Length -gt 300) { $text = $text.Substring(0, 300) + '…' }
    return "``$text``"
}

# A case as its system shows it: Testiny's TC-<id>, any other system's id as it is.
$casePrefix = if ($needs.caseSystem -eq 'Testiny') { 'TC-' } else { '' }
# The project of the links to the recording player: Testiny's, or ~ for the recording store of any other system.
$linkProject = if ($needs.caseSystem -eq 'Testiny') { Get-TestinyProject -ArtifactsPath (Join-Path $run 'artifacts') -ProjectId $needs.project } else { '~' }
$gapLines = @()
# Each note of an output with its cases, in the order of the table: one reason, such as a missing key, has many.
$outputNotes = [ordered]@{}
$shownOutputs = [System.Collections.Generic.List[object]]::new()
$lines = @('| Test | Case | Outcome | Recording | Review | Output |', '|---|---|---|---|---|---|')
foreach ($test in $selected) {
    # A result by its class (the last part of className), method and variant; a set, a review and an output by test,
    # variant and case. A missing variant reads as $null, like a test's without one.
    $class, $method = $test.test.Substring(0, $test.test.LastIndexOf('.')), $test.test.Split('.')[-1]
    $result = $results | Where-Object {
        $_.result.test.className.Split('.')[-1] -eq $class -and $_.result.test.methodName -eq $method -and $_.result.test.variant -eq $test.variant -and $_.result.outcome -ne 'Skipped'
    } | Select-Object -Last 1
    $outcome = if ($result) { $result.result.outcome } else { 'not run' }
    foreach ($case in $test.cases) {
        # Published means its video is there: the publisher leaves out a file larger than Testiny's limit.
        $ofCase = @($published | Where-Object { $_.test -eq $test.test -and $_.variant -eq $test.variant -and $_.case -eq $case })
        $set = $ofCase | Where-Object { @($_.files) | Where-Object { $_ -like '*.webm' } } | Select-Object -Last 1
        $uploadFailure = $ofCase | Where-Object { $_.error } | Select-Object -Last 1
        $recording = if ($set) { "$($set.title)$(if ($set.alreadyPublished) { ' (there already)' })" } elseif ($uploadFailure) { "not published: $($uploadFailure.error -replace '\|', '\|')" } elseif ($publish) { 'not published' } else { 'preview' }
        if ($outcome -ne 'Passed' -or ($publish -and -not $set)) { $failed = $true }
        $review = $reviews | Where-Object { $_.test -eq $test.test -and $_.variant -eq $test.variant -and $_.case -eq $case } | Select-Object -Last 1
        $diffEntry = $outputs | Where-Object { $_.test -eq $test.test -and $_.variant -eq $test.variant -and $_.case -eq $case } | Select-Object -Last 1
        $output = Format-OutputCell -Entry $diffEntry -Set $set -Outcome $outcome -Project $linkProject -Case "$casePrefix$case"
        $lines += "| ``$(Get-TestName $test)`` | $casePrefix$case | $outcome | $recording | $(Format-Review $review) | $output |"
        if ($diffEntry) { $shownOutputs.Add($diffEntry) }
        if ($diffEntry.note) {
            $note = Format-Note $diffEntry.note
            $outputNotes[$note] = @($outputNotes[$note] | Where-Object { $_ }) + "$casePrefix$case"
        }
        foreach ($gap in @($review.gaps)) {
            if (-not $gap) { continue }
            foreach ($text in @($gap.gaps)) {
                $gapLines += "- $casePrefix$case step $($gap.step) ($($gap.verdict)): $text"
            }
        }
    }
}

# An output without a row, such as an output.json that cannot be read, which has the name of its folder only.
foreach ($entry in $outputs) {
    if ($entry.note -and -not $shownOutputs.Contains($entry)) {
        $note = Format-Note $entry.note
        $outputNotes[$note] = @($outputNotes[$note] | Where-Object { $_ }) + (Format-Note $entry.test)
    }
}

if ($diffFailure) {
    $lines += @('', "**The outputs were not compared**: $(Format-Note $diffFailure)")
}

# The notes of the outputs, at most 20 with at most 20 cases each.
if ($outputNotes.Count -gt 0) {
    $lines += @('', '**Notes of the output**', '')
    foreach ($entry in @($outputNotes.GetEnumerator() | Select-Object -First 20)) {
        $ofNote = @($entry.Value | Select-Object -Unique)
        $more = if ($ofNote.Count -gt 20) { " and $($ofNote.Count - 20) more" } else { '' }
        $lines += "- $(($ofNote | Select-Object -First 20) -join ', ')${more}: $($entry.Key)"
    }
    if ($outputNotes.Count -gt 20) { $lines += "- … and $($outputNotes.Count - 20) more." }
}

# The tests -DirectOnly left out, which the pipeline records after the merge.
if ($leftOut -gt 0) {
    $lines += @('', "-DirectOnly left out $leftOut test(s) that only use changed code. Record them after the merge with the pipeline Platform.UI.Admin.Recordings: selection ``changed``, base the commit of ``main`` before the merge.")
}

if ($gapLines.Count -gt 0) {
    $lines += @('', '**Gaps of the QA reviews**', '') + $gapLines
}

# The changes of each test's output against its base (output-diff.md), only when a test's output changed.
if (@($outputs | Where-Object { $_.status -eq 'changed' }).Count -gt 0 -and (Test-Path $diffMarkdown)) {
    $lines += @('', '**Changes of the output**', '') + @(Get-Content $diffMarkdown)
}

$report = $lines -join "`n"
Set-Content -Path (Join-Path $run 'report.md') -Value $report
Write-Host ''
Write-Host $report
Write-Host ''
Write-Host "The recordings are in $(Join-Path $run 'artifacts')."
if ($env:GITHUB_STEP_SUMMARY) {
    Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $report
}

if ($failed) {
    exit 1
}

# Not the exit code of the last command, such as a comparison of the outputs that failed: a step of a workflow with the
# shell pwsh ends with it.
exit 0
