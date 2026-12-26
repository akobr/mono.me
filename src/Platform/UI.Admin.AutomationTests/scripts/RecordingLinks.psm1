#Requires -Version 7.2
# The Output column of Record-Tests.ps1: the text of a cell and its link to the comparison of the published recording with
# its base in the recording player (docs/42for.net/public/tools/recording-player, whose recording-link.js reads the link).
#
# The report is written after the recordings were published, so nothing here throws for a file or a member that is missing.
# So there is no Set-StrictMode either: an entry of output-diff.json without a member reads as one with null.

# A module does not see the preference variables of the script that imports it.
$ErrorActionPreference = 'Stop'

$script:PlayerUrl = 'https://42for.net/tools/recording-player/'

function Get-TestinyProject {
    # The Testiny project as a link names it: its key, from the link of a case (https://app.testiny.io/2SP/testcases/tc/166,
    # Reporting:Testiny:CaseUrlTemplate with the key that the run read from Testiny), else the given id. The links are in
    # the timelines of the run's recordings; a run that could not read the project's key has none.
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)] [string] $ArtifactsPath,
        [string] $ProjectId
    )

    foreach ($file in Get-ChildItem -Path $ArtifactsPath -Filter 'timeline.json' -File -Recurse -ErrorAction SilentlyContinue) {
        try {
            $timeline = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
        }
        catch {
            continue
        }

        foreach ($link in @($timeline.test.cases.url)) {
            if ($link -match '^https?://[^/?#]+/(?:[^?#]*/)?(?<project>[^/?#]+)/testcases/tc/[0-9]+') {
                return [uri]::UnescapeDataString($Matches.project)
            }
        }
    }

    return $ProjectId
}

function Get-ComparisonLink {
    # The link to a comparison in the recording player: #<project>/<case>/compare/<newer>/<older>, as linkOf of
    # recording-link.js writes it. Project is the key or the id of a Testiny project, or ~ for a recording store; Case is
    # TC-166, or the case's id in a store; Newer and Older are the names of the two sets without their case, such as
    # 20261226-6de347e. The player knows no link with one set, so without both it chooses the two. $null without a project.
    # Every part is percent-encoded, also the characters that would end the link or the cell in Markdown.
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [string] $Project,
        [Parameter(Mandatory)] [string] $Case,
        [string] $Newer,
        [string] $Older
    )

    if (-not $Project) { return $null }

    $parts = @($Project, $Case, 'compare')
    if ($Newer -and $Older) { $parts += $Newer, $Older }
    return "$script:PlayerUrl#$(($parts | ForEach-Object { [uri]::EscapeDataString($_) }) -join '/')"
}

function Format-OutputCell {
    # An output's cell: "same", "1 change", "3 changes", "new" (no base), or "not compared" (unread), with "(see note)"
    # when it has a note, which the list under the table shows; empty without an entry of output-diff.json (Entry). The
    # text of a test that passed and whose recording was published (Set, its line of recordings.jsonl) is a link to the
    # comparison: a preview, a failed test and one that was not published have nothing to open.
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [AllowNull()] [object] $Entry,
        [AllowNull()] [object] $Set,
        [string] $Outcome,
        [string] $Project,
        [Parameter(Mandatory)] [string] $Case
    )

    if (-not $Entry) { return '' }
    $text = switch ($Entry.status) {
        'same' { 'same' }
        'changed' { "$($Entry.changes) change$(if ([int] $Entry.changes -ne 1) { 's' })" }
        'new' { 'new' }
        default { 'not compared' }
    }

    $link = if ($Set -and $Outcome -eq 'Passed') {
        Get-ComparisonLink -Project $Project -Case $Case -Newer $Entry.newer -Older $Entry.older
    }
    if ($link) { $text = "[$text]($link)" }
    if ($Entry.note) { $text += ' (see note)' }
    return $text
}

Export-ModuleMember -Function Get-TestinyProject, Get-ComparisonLink, Format-OutputCell
