#Requires -Version 7.4

<#
.SYNOPSIS
    Replaces the secrets of a run by *** in every file of its results, before anything of them is shown or uploaded.

.DESCRIPTION
    The last line of the masking of the three automation workflows (Platform.UI.Admin.AutomationTests.yml,
    Platform.Cli.AutomationTests.yml, Platform.Journeys.AutomationTests.yml). The repository is public, and so are its
    artifacts and job summaries, while GitHub masks its secrets only in its log and its summary, never in a file. The
    suites mask what they write themselves; run.log, TUnit's TRX report and its job summary hold whatever a failure's
    message held.

    1. Deletes TUnit's HTML report (*-report.html, and the copy the TRX report keeps below In/): its data is compressed,
       so no secret in it can be replaced. The workflows switch it off; this is for the day they don't. With
       -KeepHtmlReport it stays: a run against the admin UI's mock, whose user and data are fake, has no secret.
    2. Replaces in every other file
       - each value of a variable MASK_* (at least 4 characters), as written and in every form a file can hold it:
         JSON-escaped, XML- or HTML-escaped, URL-encoded, and two of them on top of each other (the JSON that sform
         printed, inside a TRX report or a line of results.jsonl);
       - everything shaped like the API key of a 2S machine, 2s.<machine>.<secret> (StructuredApiKey), which a test
         created during the run, so nobody knows its value here. SecretScanner of Cli.Automation has the same shape.
       A file is read as bytes, so one that ends in the middle of a character, or that is no text at all, is masked too,
       and one without a secret is not written.
    3. With -Summary, appends the masked file of that name to the job summary ($env:GITHUB_STEP_SUMMARY): the steps
       before write there instead of into the summary, which nobody can change once their step has ended.

    A file that cannot be read or written is deleted and named. The script throws when even that fails, so the upload,
    which needs the success of this step, does not run. A folder that does not exist has nothing to mask. No value is
    printed.

    It is PowerShell because the image of the admin UI's job has no Python.

.PARAMETER Path
    The folder of the results.

.PARAMETER Summary
    The name of the file in the folder that becomes the job summary; left out when it does not exist.

.PARAMETER KeepHtmlReport
    Keeps TUnit's HTML report: only for a run that got no secret.

.EXAMPLE
    $env:MASK_USER_0_PASSWORD = '<password>'
    ./src/Platform/Automation.Shared/scripts/Protect-TestResults.ps1 -Path TestResults/cli-automation -Summary summary.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Path,

    [string] $Summary,

    [switch] $KeepHtmlReport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$mask = '***'
$minimumLength = 4
$keyPattern = [regex]::new('2s\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}', 'CultureInvariant')

# One character per byte, both ways, so a file's bytes become a string to search in and come back unchanged.
$bytes = [System.Text.Encoding]::Latin1
$utf8 = [System.Text.UTF8Encoding]::new($false)

# JSON: the characters that $escaped says, and every control and every character outside ASCII unless $ascii is false, as
# \uXXXX ($format: its digits in upper or lower case); a backslash as \\, a quote as \" unless it is among $escaped, and
# the short forms of the controls.
function ConvertTo-JsonForm([string] $text, [string] $escaped, [bool] $ascii, [string] $format) {
    $short = @{ [char] 8 = '\b'; [char] 9 = '\t'; [char] 10 = '\n'; [char] 12 = '\f'; [char] 13 = '\r' }
    $form = [System.Text.StringBuilder]::new()
    foreach ($character in $text.ToCharArray()) {
        $code = [int] $character
        if ($character -eq [char] '\') {
            [void] $form.Append('\\')
        }
        elseif ($short.ContainsKey($character)) {
            [void] $form.Append($short[$character])
        }
        elseif ($escaped.Contains($character) -or $code -lt 0x20 -or ($ascii -and $code -gt 0x7E)) {
            [void] $form.Append('\u').Append($code.ToString($format))
        }
        elseif ($character -eq [char] '"') {
            [void] $form.Append('\"')
        }
        else {
            [void] $form.Append($character)
        }
    }

    $form.ToString()
}

# Every way a writer of the results puts the text into a file.
function Get-Form([string] $text) {
    # What the default encoder of System.Text.Json writes as \uXXXX besides the controls and all outside ASCII.
    $default = '"&''+<>`'
    $xml = $text.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
    @(
        $text
        ConvertTo-JsonForm $text '' $false 'X4'
        ConvertTo-JsonForm $text '' $true 'X4'
        ConvertTo-JsonForm $text '' $true 'x4'
        ConvertTo-JsonForm $text $default $true 'X4'
        ConvertTo-JsonForm $text $default $true 'x4'
        $xml
        $xml.Replace('"', '&quot;')
        $xml.Replace('"', '&quot;').Replace("'", '&apos;')
        [System.Net.WebUtility]::HtmlEncode($text)
        [uri]::EscapeDataString($text)
        [System.Net.WebUtility]::UrlEncode($text)
    )
}

# The values of MASK_*, also without the blanks around them: a value pasted into GitHub with a line break at its end
# reaches the tests trimmed.
$secrets = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($variable in [Environment]::GetEnvironmentVariables().GetEnumerator()) {
    if (-not ([string] $variable.Key).StartsWith('MASK_', [StringComparison]::Ordinal)) { continue }
    $value = [string] $variable.Value
    if ($value.Trim().Length -ge $minimumLength) {
        [void] $secrets.Add($value)
        [void] $secrets.Add($value.Trim())
    }
    elseif ($value.Length -gt 0) {
        Write-Host "::warning::$($variable.Key) has fewer than $minimumLength characters and is not masked: it would hide such text everywhere."
    }
}

# The longest first, so a value that is part of another one does not leave the rest of it behind.
$forms = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($secret in $secrets) {
    foreach ($form in (Get-Form $secret)) {
        foreach ($nested in (Get-Form $form)) {
            [void] $forms.Add($bytes.GetString($utf8.GetBytes($nested)))
        }
    }
}

$forms = @($forms | Sort-Object -Property Length -Descending)

# Deletes the file and says why; throws when it cannot.
function Write-Deletion([System.IO.FileInfo] $file, [string] $reason) {
    [System.IO.File]::Delete($file.FullName)
    Write-Host "Deleted $($file.FullName): $reason"
}

if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
    Write-Host "There is no folder $Path, so nothing to mask."
    return
}

$folder = (Resolve-Path -LiteralPath $Path).ProviderPath
$masked = 0
$files = @(Get-ChildItem -LiteralPath $folder -Recurse -File -Force)
foreach ($file in $files) {
    if (-not $KeepHtmlReport -and $file.Name -like '*-report.html') {
        Write-Deletion $file "TUnit's HTML report is compressed, so it cannot be masked."
        continue
    }

    try {
        $text = $bytes.GetString([System.IO.File]::ReadAllBytes($file.FullName))
        $result = $text
        foreach ($form in $forms) {
            $result = $result.Replace($form, $mask, [StringComparison]::Ordinal)
        }

        $result = $keyPattern.Replace($result, $mask)
        if (-not [string]::Equals($result, $text, [StringComparison]::Ordinal)) {
            [System.IO.File]::WriteAllBytes($file.FullName, $bytes.GetBytes($result))
            $masked++
            Write-Host "Masked a secret in $($file.FullName)"
        }
    }
    catch {
        Write-Deletion $file "it cannot be masked ($($_.Exception.GetBaseException().GetType().Name))."
    }
}

Write-Host "$($files.Count) file(s) read, $masked with a secret."

if ($Summary) {
    $source = Join-Path $folder $Summary
    if ($env:GITHUB_STEP_SUMMARY -and (Test-Path -LiteralPath $source -PathType Leaf)) {
        [System.IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, [System.IO.File]::ReadAllText($source, $utf8), $utf8)
    }
}
