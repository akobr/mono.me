#Requires -Version 7.2
<#
.SYNOPSIS
    Records the admin UI's tests as narrated videos and publishes them to their Testiny cases.

.DESCRIPTION
    The recording routine of docs/Platform/UI.Admin.AutomationTests/automation-tests.md ("Record a test"). It runs these
    steps:

    1. Checks: when publishing, the working tree is clean, the commit is pushed, and the Testiny API key is at hand. The
       key comes from UITESTS_Reporting__Testiny__ApiKey, or from Reporting:Testiny:ApiKey of the project's user secrets;
       a preview uses it when it is there, for the cases' expected results, titles and links.
    2. Selects the tests (the explicit test RecordingSelectionUpdate, see RecordingSelector):
       - Changed (the default): the tests the work since the merge base with -Base changed, and the tests that use a
         changed page-object member;
       - All, Cases (-Cases, Testiny ids) or Area (-Area, a folder of Tests/).
    3. Builds the tests for Linux.
    4. Serves the admin UI's e2e mock build and runs the selected tests against it in Playwright's Linux images (the same
       Chromium and fonts as CI): the profile mock,recording, plus mobile for the [PhoneOnly] tests. The UI is built
       from the working tree, and the tests' container shares its network, so the UI is on 127.0.0.1:4174, where its
       service worker (MSW) runs.
    5. Each recording of a test that passed gets its QA review (review.json): the checks of each case step, and Claude's
       verdict with the evidence and the gaps when the key is at hand (UITESTS_Recording__Review__Anthropic__ApiKey, or
       Recording:Review:Anthropic:ApiKey of the project's user secrets; without it the reviews have the checks only).
    6. Each recording of a test that passed goes to its Testiny case with its review (Recording:Publish), and the script
       prints a Markdown table of the cases, with each review's verdict, and the gaps the reviews found, for the pull
       request's description. It exits non-zero when a selected test did not pass or a recording was not published.

    -Preview records without publishing (uncommitted work allowed). -NoContainer runs on this machine against a mock UI
    on 127.0.0.1:4174 (npm run build:e2e and vite preview, or the CI job's): a preview only, never published.
    -InImage is for a run that is already inside the Playwright image with that mock UI, such as the pipeline
    Platform.UI.Admin.Recordings.yml; it publishes. -PullRequest names the pull request the recordings are of, in their
    timeline.json; by default the open pull request of the branch, when the GitHub CLI (gh) knows one.

    Settings: every UITESTS_* variable of the caller reaches the tests (also in the container), unless the script sets it
    itself; e.g. UITESTS_Recording__ChapterCards=false records the videos without the step cards.

.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview
.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1
.EXAMPLE
    pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Selection Cases -Cases 2,18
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
    'UITESTS_Execution__ArtifactsPath', 'RECORDING_SELECTION', 'RECORDING_BASE', 'RECORDING_CASES', 'RECORDING_AREA',
    'RECORDING_OUTPUT')
$callerEnvironment = @{}
foreach ($name in $scriptVariables) { $callerEnvironment[$name] = [Environment]::GetEnvironmentVariable($name) }

function Restore-CallerEnvironment([string[]] $Names = $scriptVariables) {
    foreach ($name in $Names) {
        [Environment]::SetEnvironmentVariable($name, $callerEnvironment[$name])
    }
}

# 1. Checks
$testinyKey = $env:UITESTS_Reporting__Testiny__ApiKey
if ($publish) {
    # A job of the pipeline (-InImage) records the commit it checked out; its builds may touch generated files.
    if (-not $InImage -and (git status --porcelain)) {
        throw 'Commit the work first: a published recording names its commit, which must hold the test as it was recorded.'
    }

    if (-not (git branch -r --contains $commit)) {
        throw "Push $branch first: a published recording names its commit, which must be one anyone can open."
    }
}

# The Testiny key: publishing needs it; a preview uses it when it is at hand, for the cases' expected results, titles
# and links.
if (-not $testinyKey) {
    $prefix = 'Reporting:Testiny:ApiKey = '
    $line = dotnet user-secrets list --project $project 2>$null | Where-Object { $_.StartsWith($prefix) }
    if ($line) {
        $testinyKey = $line.Substring($prefix.Length).Trim()
    }
    elseif ($publish) {
        throw 'No Testiny API key: set Reporting:Testiny:ApiKey in the user secrets of the project or UITESTS_Reporting__Testiny__ApiKey.'
    }
    else {
        Write-Warning 'No Testiny API key: the preview shows no expected results.'
    }
}

# The Claude key of the QA reviews: optional; without it the reviews have the checks only.
if (-not $env:UITESTS_Recording__Review__Anthropic__ApiKey) {
    $prefix = 'Recording:Review:Anthropic:ApiKey = '
    $line = dotnet user-secrets list --project $project 2>$null | Where-Object { $_.StartsWith($prefix) }
    if ($line) {
        $env:UITESTS_Recording__Review__Anthropic__ApiKey = $line.Substring($prefix.Length).Trim()
    }
    else {
        Write-Warning 'No Claude API key (Recording:Review:Anthropic:ApiKey): the QA reviews have the checks only.'
    }
}

New-Item -ItemType Directory -Force -Path $run | Out-Null

# 2. Selection, from the sources of the working tree (the explicit test needs no target)
Write-Host "Selecting the tests ($Selection)…"
dotnet build $project -c Release -nologo -v q | Out-Host
Assert-Success 'Building the tests'
$selectionFile = Join-Path $run 'recording-selection.json'
$env:RECORDING_SELECTION = $Selection
$env:RECORDING_BASE = $Base
$env:RECORDING_CASES = $Cases -join ','
$env:RECORDING_AREA = $Area
$env:RECORDING_OUTPUT = $selectionFile
try {
    Remove-Item Env:UITESTS_PROFILE -ErrorAction SilentlyContinue
    dotnet run --no-build -c Release --project $project -- --treenode-filter '/*/*/RecordingSelectionUpdate/*' --results-directory (Join-Path $run 'selection') | Out-Null
    Assert-Success 'Selecting the tests'
}
finally {
    Restore-CallerEnvironment @('UITESTS_PROFILE', 'RECORDING_SELECTION', 'RECORDING_BASE', 'RECORDING_CASES', 'RECORDING_AREA', 'RECORDING_OUTPUT')
}

$selected = (Get-Content $selectionFile -Raw | ConvertFrom-Json).tests
if (-not $selected) {
    Write-Host 'No test to record.'
    exit 0
}

Write-Host "$(@($selected).Count) test(s) to record:"
$selected | ForEach-Object { Write-Host "  $($_.test) (case $($_.cases -join ', '))$(if ($_.phone) { ', phone' }): $($_.reason)" }
if (@($selected).Count -gt $MaxTests -and -not $Force) {
    throw "$(@($selected).Count) tests are more than -MaxTests $MaxTests; record them with -Force, or narrow the selection (-Selection Cases or Area)."
}

# 3. and 4. Build for Linux, serve the mock UI, run the tests per layout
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
if ($env:UITESTS_Recording__Review__Anthropic__ApiKey) {
    $settings['UITESTS_Recording__Review__Anthropic__ApiKey'] = $env:UITESTS_Recording__Review__Anthropic__ApiKey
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
            $arguments = @('run', '--rm', '--ipc=host', "--network=container:$uiContainer", '-v', "${app}:/app:ro", '-v', "${run}:/out", '-w', '/app')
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

# 6. The report: the published cases with their reviews, what did not pass or was not published, and the gaps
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

$gapLines = @()
$lines = @('| Test | Case | Outcome | Recording | Review |', '|---|---|---|---|---|')
foreach ($test in $selected) {
    $method = $test.test.Split('.')[-1]
    $result = $results | Where-Object { $_.result.test.methodName -eq $method -and $_.result.outcome -ne 'Skipped' } | Select-Object -Last 1
    $outcome = if ($result) { $result.result.outcome } else { 'not run' }
    foreach ($case in $test.cases) {
        # Published means its video is there: the publisher leaves out a file larger than Testiny's limit.
        $set = $published | Where-Object { $_.test -eq $test.test -and $_.case -eq $case -and (@($_.files) | Where-Object { $_ -like '*.webm' }) } | Select-Object -Last 1
        $uploadFailure = $published | Where-Object { $_.test -eq $test.test -and $_.case -eq $case -and $_.error } | Select-Object -Last 1
        $recording = if ($set) { "$($set.title)$(if ($set.alreadyPublished) { ' (there already)' })" } elseif ($uploadFailure) { "not published: $($uploadFailure.error -replace '\|', '\|')" } elseif ($publish) { 'not published' } else { 'preview' }
        if ($outcome -ne 'Passed' -or ($publish -and -not $set)) { $failed = $true }
        $review = $reviews | Where-Object { $_.test -eq $test.test -and $_.case -eq $case } | Select-Object -Last 1
        $lines += "| ``$($test.test)`` | TC-$case | $outcome | $recording | $(Format-Review $review) |"
        foreach ($gap in @($review.gaps)) {
            if (-not $gap) { continue }
            foreach ($text in @($gap.gaps)) {
                $gapLines += "- TC-$case step $($gap.step) ($($gap.verdict)): $text"
            }
        }
    }
}

if ($gapLines.Count -gt 0) {
    $lines += @('', '**Gaps of the QA reviews**', '') + $gapLines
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
