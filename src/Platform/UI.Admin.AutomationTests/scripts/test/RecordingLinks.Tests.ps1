#Requires -Version 7.4
# Pester 5 tests of RecordingLinks.psm1, the links of the Output column of Record-Tests.ps1. The links are read back by the
# recording player's own recording-link.js, with Node, which needs no package for it.
#
#   Import-Module Pester -MinimumVersion 5.5.0
#   $configuration = New-PesterConfiguration
#   $configuration.Run.Path = 'src/Platform/UI.Admin.AutomationTests/scripts/test'
#   $configuration.Output.Verbosity = 'Detailed'
#   Invoke-Pester -Configuration $configuration

BeforeDiscovery {
    # A link's parts, the link, and what the player reads from it.
    $newer, $older = '20261226-6de347e', '20261224-3e91e25'
    $links = @(
        @{ Name = 'two sets of a project by its key'; Project = '2SP'; Case = 'TC-166'; Newer = $newer; Older = $older
            Fragment = "#2SP/TC-166/compare/$newer/$older"; Read = @{ project = '2SP'; caseId = '166'; newer = $newer; older = $older } }
        @{ Name = 'two sets of a project by its id'; Project = '1'; Case = 'TC-2'; Newer = $newer; Older = $older
            Fragment = "#1/TC-2/compare/$newer/$older"; Read = @{ project = '1'; caseId = '2'; newer = $newer; older = $older } }
        @{ Name = 'two sets of a variant'; Project = '2SP'; Case = 'TC-105'; Newer = "$newer-maximum_raised"; Older = "$older-maximum_raised"
            Fragment = "#2SP/TC-105/compare/$newer-maximum_raised/$older-maximum_raised"
            Read = @{ project = '2SP'; caseId = '105'; newer = "$newer-maximum_raised"; older = "$older-maximum_raised" } }
        @{ Name = 'two sets of a recording store'; Project = '~'; Case = 'SCH-TYP-06'; Newer = $newer; Older = $older
            Fragment = "#~/SCH-TYP-06/compare/$newer/$older"; Read = @{ project = '~'; caseId = 'SCH-TYP-06'; newer = $newer; older = $older } }
        @{ Name = 'sets that are not known'; Project = '2SP'; Case = 'TC-166'; Newer = $null; Older = $null
            Fragment = '#2SP/TC-166/compare'; Read = @{ project = '2SP'; caseId = '166'; newer = $null; older = $null } }
        @{ Name = 'the newer set alone, which no link can hold'; Project = '2SP'; Case = 'TC-166'; Newer = $newer; Older = $null
            Fragment = '#2SP/TC-166/compare'; Read = @{ project = '2SP'; caseId = '166'; newer = $null; older = $null } }
        @{ Name = 'the older set alone'; Project = '2SP'; Case = 'TC-166'; Newer = $null; Older = $older
            Fragment = '#2SP/TC-166/compare'; Read = @{ project = '2SP'; caseId = '166'; newer = $null; older = $null } }
        @{ Name = 'a project with characters of an address and of Markdown'; Project = 'A|b (c)/[d]#%`'; Case = 'TC-1'; Newer = $newer; Older = $older
            Fragment = "#A%7Cb%20%28c%29%2F%5Bd%5D%23%25%60/TC-1/compare/$newer/$older"
            Read = @{ project = 'A|b (c)/[d]#%`'; caseId = '1'; newer = $newer; older = $older } }
    )
}

BeforeAll {
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    Import-Module (Join-Path $PSScriptRoot '..' 'RecordingLinks.psm1') -Force
    $script:Player = 'https://42for.net/tools/recording-player/'
    $script:Reader = Join-Path $PSScriptRoot '../../../../../docs/42for.net/public/tools/recording-player/recording-link.js'
    $script:Node = Get-Command 'node' -CommandType Application -ErrorAction Ignore | Select-Object -First 1

    # What the player reads from the address: the object of parseLink, or $null for an address that is no link.
    function Read-Link([string] $Address) {
        # Node makes the address of the module: on Linux [uri] takes a path like /home/… for a relative one, without an AbsoluteUri.
        $code = "import { pathToFileURL } from 'node:url'; const { parseLink } = await import(pathToFileURL(process.argv[1])); " +
            'console.log(JSON.stringify(parseLink(new URL(process.argv[2]).hash)))'
        $json = & $script:Node --input-type=module -e $code (Resolve-Path $script:Reader).Path $Address
        $LASTEXITCODE | Should -Be 0 -Because 'Node reads the link'
        $json | ConvertFrom-Json
    }

    # An entry of output-diff.json, and the line of recordings.jsonl of a published set.
    function Get-Entry([string] $Status, $Changes, $Newer, $Older, $Note) {
        [pscustomobject]@{ status = $Status; changes = $Changes; newer = $Newer; older = $Older; note = $Note }
    }

    $script:Set = [pscustomobject]@{ system = 'Testiny'; case = '166'; title = 'Recording 2026-12-26 6de347e'; files = @('case-166-20261226-6de347e.webm') }
    $script:Row = @{ Set = $script:Set; Outcome = 'Passed'; Project = '2SP'; Case = 'TC-166' }
}

Describe 'Get-ComparisonLink' {
    It 'writes the link for <Name>, which the player reads' -ForEach $links {
        $link = Get-ComparisonLink -Project $Project -Case $Case -Newer $Newer -Older $Older

        $link | Should -BeExactly "$script:Player$Fragment"

        # Without Node the link is only compared on a computer; in CI it has to be read.
        if (-not $script:Node -and $env:CI -ne 'true') {
            Set-ItResult -Skipped -Because 'there is no Node to read the link with'
            return
        }

        $found = Read-Link $link
        $found | Should -Not -BeNullOrEmpty
        $found.mode | Should -BeExactly 'compare'
        $found.step | Should -BeNullOrEmpty
        foreach ($part in $Read.Keys) { $found.$part | Should -BeExactly $Read[$part] -Because "it is the $part" }
    }

    It 'has no link without a project' {
        Get-ComparisonLink -Project '' -Case 'TC-166' -Newer '20261226-6de347e' -Older '20261224-3e91e25' | Should -BeNullOrEmpty
    }
}

Describe 'Get-TestinyProject' {
    BeforeEach {
        $script:Artifacts = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))

        # The timeline of a test whose cases have the links; the names of the folders order the files.
        function Write-Timeline([string] $Test, [object[]] $Links, [string] $Text) {
            $folder = New-Item -ItemType Directory -Force -Path (Join-Path $script:Artifacts "20261226-123836-8ihq/$Test")
            $cases = @($Links | ForEach-Object { @{ id = '166'; url = $_ } })
            $timeline = $Text ? $Text : (@{ schema = '42.ui-automation.timeline.v1'; test = @{ cases = $cases } } | ConvertTo-Json -Depth 5)
            Set-Content -Path (Join-Path $folder 'timeline.json') -Value $timeline
        }
    }

    It 'takes the project from the link <Link>' -ForEach @(
        @{ Link = 'https://app.testiny.io/2SP/testcases/tc/166'; Expected = '2SP' }
        @{ Link = 'https://testiny.example.com/app/2SP/testcases/tc/166?folder=3'; Expected = '2SP' }
        @{ Link = 'https://app.testiny.io/3/testcases/tc/166'; Expected = '3' }
        @{ Link = 'https://app.testiny.io/My%20project%2F1/testcases/tc/166'; Expected = 'My project/1' }
    ) {
        Write-Timeline -Test 'A' -Links $Link
        Get-TestinyProject -ArtifactsPath $script:Artifacts -ProjectId '1' | Should -BeExactly $Expected
    }

    It 'passes over what names no project: a file that cannot be read, a case without a link and a link of another system' {
        Write-Timeline -Test 'A' -Text '{ "test": '
        Write-Timeline -Test 'B' -Text '[]'
        Write-Timeline -Test 'C' -Links $null, 'https://github.com/akobr/mono.me/blob/main/cases/JRN-CFG-01.md'
        Get-TestinyProject -ArtifactsPath $script:Artifacts -ProjectId '1' | Should -BeExactly '1'

        Write-Timeline -Test 'D' -Links 'https://app.testiny.io/2SP/testcases/tc/166'
        Get-TestinyProject -ArtifactsPath $script:Artifacts -ProjectId '1' | Should -BeExactly '2SP'
    }

    It 'takes the id without artifacts, and nothing without an id' {
        Get-TestinyProject -ArtifactsPath $script:Artifacts -ProjectId 1 | Should -BeExactly '1'
        Get-TestinyProject -ArtifactsPath $script:Artifacts -ProjectId $null | Should -BeNullOrEmpty
    }
}

Describe 'Format-OutputCell' {
    It 'links <Expected> of a published recording to its comparison' -ForEach @(
        @{ Status = 'same'; Changes = 0; Expected = 'same' }
        @{ Status = 'changed'; Changes = 1; Expected = '1 change' }
        @{ Status = 'changed'; Changes = 3; Expected = '3 changes' }
        @{ Status = 'unread'; Changes = $null; Expected = 'not compared' }
    ) {
        $entry = Get-Entry $Status $Changes '20261226-6de347e' '20261224-3e91e25'
        Format-OutputCell -Entry $entry @script:Row |
            Should -BeExactly "[$Expected]($($script:Player)#2SP/TC-166/compare/20261226-6de347e/20261224-3e91e25)"
    }

    It 'lets the player choose the sets without a base' {
        $entry = Get-Entry 'new' $null '20261226-6de347e' $null
        Format-OutputCell -Entry $entry @script:Row | Should -BeExactly "[new]($($script:Player)#2SP/TC-166/compare)"
    }

    It 'reads a report without the names of the sets' {
        $entry = [pscustomobject]@{ status = 'changed'; changes = 2; note = $null }
        Format-OutputCell -Entry $entry @script:Row | Should -BeExactly "[2 changes]($($script:Player)#2SP/TC-166/compare)"
    }

    It 'keeps the hint at a note out of the link' {
        $entry = Get-Entry 'same' 0 '20261226-6de347e' '20261224-3e91e25' 'the base is not known to be on this branch''s history'
        Format-OutputCell -Entry $entry @script:Row |
            Should -BeExactly "[same]($($script:Player)#2SP/TC-166/compare/20261226-6de347e/20261224-3e91e25) (see note)"
    }

    It 'has no link for <Name>' -ForEach @(
        @{ Name = 'a preview or a recording that was not published'; Change = @{ Set = $null } }
        @{ Name = 'a test that failed'; Change = @{ Outcome = 'Failed' } }
        @{ Name = 'a test that did not run'; Change = @{ Outcome = 'not run' } }
        @{ Name = 'a project that is not known'; Change = @{ Project = '' } }
    ) {
        $row = $script:Row.Clone()
        foreach ($key in $Change.Keys) { $row[$key] = $Change[$key] }
        $entry = Get-Entry 'changed' 3 '20261226-6de347e' '20261224-3e91e25' 'a note'

        Format-OutputCell -Entry $entry @row | Should -BeExactly '3 changes (see note)'
    }

    It 'is empty for a test without an output' {
        Format-OutputCell -Entry $null @script:Row | Should -BeExactly ''
    }

    It 'stays one cell and one link with any project' {
        $row = $script:Row.Clone()
        $row.Project = "a|b)`n[c] d"
        $cell = Format-OutputCell -Entry (Get-Entry 'changed' 3 '20261226-6de347e' '20261224-3e91e25') @row

        $cell | Should -Match '^\[3 changes\]\([^\s|()\[\]]+\)\z'
    }
}
