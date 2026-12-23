#Requires -Version 7.4

<#
.SYNOPSIS
    Copies the results of a run into a new folder with every secret replaced by ***, before anything of them is shown or
    uploaded.

.DESCRIPTION
    The last line of the masking of the three automation workflows (Platform.UI.Admin.AutomationTests.yml,
    Platform.Cli.AutomationTests.yml, Platform.Journeys.AutomationTests.yml). The repository is public, and so are its
    artifacts and job summaries, while GitHub masks its secrets only in its log and its summary, never in a file. The
    suites mask what they write themselves; run.log, TUnit's TRX report and its job summary hold whatever a failure's
    message held.

    It copies, and the workflows upload only the copy: GitHub stops the shell of a cancelled step, not the tests it
    started, so they can go on writing into their results after this script has read them.

    1. Leaves out the files named by -Exclude, whose content cannot be masked (traces, videos) or is not for the public,
       and TUnit's HTML report (*-report.html, and the copy the TRX report keeps below In/), whose data is compressed.
       The workflows switch that report off; this is for the day they don't. With -KeepHtmlReport it is copied: a run
       against the admin UI's mock, whose user and data are fake, has no secret. Links are never followed.
    2. Collects the secrets: the values of the variables MASK_* (at least 4 characters), and what a test created during
       the run, so nobody knows its value here, wherever a file has it whole: the API key of a 2S machine,
       2s.<machine>.<secret> (StructuredApiKey), an access token (a JWT), and the values that sform prints under
       "Client secret:", "Certificate password:" and the JSON members of SecretScanner (Cli.Automation).
    3. Replaces each of them in every other file and in the names of the files, as written and in every form a file can
       hold it: JSON-escaped, XML- or HTML-escaped, URL-encoded, and two of them on top of each other (the JSON that
       sform printed, inside a TRX report or a line of results.jsonl). Then each part of one that has at least 12
       characters (a letter outside ASCII counts as two or more), in one form: an assertion of TUnit shows 50 characters
       around the first difference of two texts, and a line can break inside a secret.
    4. With -Summary, appends the masked file of that name to the job summary ($env:GITHUB_STEP_SUMMARY): the steps
       before write there instead of into the summary, which nobody can change once their step has ended. GitHub drops a
       summary over 1 MiB, so a longer one is cut.

    A file is read as bytes, so one that ends in the middle of a character, or that is no text at all, is masked too, and
    every other byte stays. A file that cannot be read is not copied, and named. When a copy cannot be written the script
    throws, so the upload, which needs the success of this step, does not run. A folder that does not exist has nothing to
    mask. No value is printed.

    What it cannot find: a secret inside a picture or a compressed file, a part of fewer than 12 characters, an encoding
    that is none of the above (base64), a part that is escaped twice, a key that is split inside its first three
    characters, and a secret that is neither in a MASK_* variable nor whole and of one of the shapes above in some file,
    so not a part of a machine's key when every file has *** in place of the whole one. The suites keep those out: what a
    test registers with Scope.AddSecret is masked, its parts too, in the failures TUnit prints, and whole in everything
    else the library writes.

    It is PowerShell because the image of the admin UI's job has no Python.

.PARAMETER Path
    The folder of the results. Nothing in it is changed.

.PARAMETER Destination
    The folder of the masked copies: a new or an empty one, outside of -Path.

.PARAMETER Exclude
    The names of the files that are not copied, with the wildcards of -like.

.PARAMETER Summary
    The name of the file in the folder that becomes the job summary; left out when it does not exist.

.PARAMETER KeepHtmlReport
    Copies TUnit's HTML report too: only for a run that got no secret.

.EXAMPLE
    $env:MASK_USER_0_PASSWORD = '<password>'
    ./src/Platform/Automation.Shared/scripts/Protect-TestResults.ps1 -Path TestResults/cli-automation `
        -Destination TestResults/cli-automation-masked -Exclude '*.zip' -Summary summary.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Path,

    [Parameter(Mandatory)]
    [string] $Destination,

    [string[]] $Exclude = @(),

    [string] $Summary,

    [switch] $KeepHtmlReport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$mask = '***'
$minimumLength = 4

# The shortest part of a secret that is replaced on its own, and the length of the blocks it is found by: a part of
# twice a block less one character always holds a whole block that starts at a multiple of the block's length.
$minimumPart = 12
$blockLength = 6

$maximumSummary = 1000 * 1024

# What a test creates. The same shapes are in mask-log.sed, which masks the log of the run: change both. Around a printed
# value there may be blanks, line breaks and the colors of a terminal, each also as JSON writes it, once or more often.
$color = '(?:\x1b|\\+u001[bB])\[[0-9;]*m'
$blank = "(?:\s|\\+[nrt]|$color)*"
$keyPattern = [regex]::new('2s\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}', 'CultureInvariant')
$keyHerePattern = [regex]::new("\G$keyPattern", 'CultureInvariant')
$tokenPattern = [regex]::new('eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}', 'CultureInvariant')
$printedPattern = [regex]::new(
    ('(?:(?:AccessKey|ClientSecret|CertificatePassword|AccessToken|RefreshToken)(?<quote>\\*(?:"|u0022|&quot;|&#34;))BLANK:BLANK\k<quote>(?:COLOR)*' +
    '|(?:Client secret|Certificate password):BLANK)(?<value>[A-Za-z0-9._~+/=-]{12,})').Replace('BLANK', $blank).Replace('COLOR', $color),
    'CultureInvariant')

# What a terminal or a log can put inside a key: a color, or the end of a line with the indent of the next one, both also
# as JSON writes them. The secret of a key has 43 characters (32 bytes as base64url), so a shorter one was split.
$splitPattern = [regex]::new("$color|(?:\r?\n|(?:\\+r)?\\+n)(?:[ \t]|\\+t)*", 'CultureInvariant')
$keySecretLength = 43

# How far a key is looked for from its start. The match of a whole file gets slow with many texts that only look like one.
$keyWindow = 1024

# One character of a secret in the forms that escape it, one pattern for each kind of form.
$jsonEscape = [regex]::new('\\u[0-9A-Fa-f]{4}|\\.', 'CultureInvariant')
$markupEscape = [regex]::new('&#?[A-Za-z0-9]+;', 'CultureInvariant')
$urlEscape = [regex]::new('%[0-9A-Fa-f]{2}', 'CultureInvariant')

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

# The text in a URL with the digits of its %XX in upper case and in lower case.
function Get-UrlForm([string] $encoded) {
    $encoded
    [regex]::Replace($encoded, '%[0-9A-F]{2}', { param($match) $match.Value.ToLowerInvariant() })
}

# Every way a writer of the results puts the text into a file, by the pattern of its escapes; the text itself has none.
function Get-FormByEscape([string] $text) {
    @{ Escape = $null; Forms = @($text) }

    # Nothing escapes these characters.
    if ($text -cmatch '^[A-Za-z0-9._-]+$') { return }

    # What the default encoder of System.Text.Json writes as \uXXXX besides the controls and all outside ASCII.
    $default = '"&''+<>`'
    @{
        Escape = $jsonEscape
        Forms = @(
            ConvertTo-JsonForm $text '' $false 'X4'
            ConvertTo-JsonForm $text '' $true 'X4'
            ConvertTo-JsonForm $text '' $true 'x4'
            ConvertTo-JsonForm $text $default $true 'X4'
            ConvertTo-JsonForm $text $default $true 'x4'
        )
    }

    $xml = $text.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
    @{
        Escape = $markupEscape
        Forms = @(
            $xml
            $xml.Replace('"', '&quot;')
            $xml.Replace('"', '&quot;').Replace("'", '&apos;')
            [System.Net.WebUtility]::HtmlEncode($text)
        )
    }

    # .NET escapes ! ' ( ) * in a URL, JavaScript's encodeURIComponent does not; URLSearchParams and .NET's UrlEncode
    # write a blank as +, and each leaves other marks as they are.
    $url = [uri]::EscapeDataString($text)
    $component = $url.Replace('%21', '!').Replace('%27', "'").Replace('%28', '(').Replace('%29', ')').Replace('%2A', '*')
    @{
        Escape = $urlEscape
        Forms = @(
            Get-UrlForm $url
            Get-UrlForm $component
            Get-UrlForm ([System.Net.WebUtility]::UrlEncode($text))
            Get-UrlForm ($url.Replace('%20', '+').Replace('%2A', '*').Replace('~', '%7E'))
        )
    }
}

function Get-Form([string] $text) { (Get-FormByEscape $text).Forms }

# For each character of the form the number of the secret's character that it belongs to: those of one escape have one
# number. Null when nothing is escaped.
function Get-Position([string] $form, [regex] $escape) {
    $found = @($escape ? $escape.Matches($form) : @())
    if ($found.Count -eq 0) { return $null }

    $positions = [int[]]::new($form.Length)
    $number = 0
    $next = 0
    foreach ($match in $found) {
        for (; $next -lt $match.Index; $next++) { $positions[$next] = $number++ }
        for (; $next -lt $match.Index + $match.Length; $next++) { $positions[$next] = $number }
        $number++
    }

    for (; $next -lt $form.Length; $next++) { $positions[$next] = $number++ }
    , $positions
}

function ConvertTo-ByteText([string] $text) { $bytes.GetString($utf8.GetBytes($text)) }

# The file as a string of its bytes. The tests may still have it open for writing.
function Read-ByteText([string] $file) {
    $stream = [System.IO.FileStream]::new($file, 'Open', 'Read', ([System.IO.FileShare] 'ReadWrite, Delete'))
    try {
        $content = [System.IO.MemoryStream]::new()
        $stream.CopyTo($content)
        $bytes.GetString($content.GetBuffer(), 0, [int] $content.Length)
    }
    finally {
        $stream.Dispose()
    }
}

# Whether the key names its machine, base64url of <organization>:<project>:<machine> (StructuredApiKey). Two lines that
# were joined into one can look like a key and be none: "format 2s.key-values.v1" and "Imported: 3".
function Test-Key([string] $key) {
    $machine = $key.Split('.')[1].Replace('-', '+').Replace('_', '/')
    try {
        $decoded = $utf8.GetString([Convert]::FromBase64String($machine.PadRight([int] [Math]::Ceiling($machine.Length / 4) * 4, '=')))
        @($decoded.Split(':', 3) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -eq 3
    }
    catch [FormatException] {
        $false
    }
}

# Adds the secrets of the text that a test created to the set.
function Add-CreatedSecret([string] $text, [System.Collections.Generic.HashSet[string]] $created) {
    foreach ($match in $tokenPattern.Matches($text)) { [void] $created.Add($match.Value) }

    # A word in the place of a value ("Client secret: authentication failed") is masked there, but not everywhere.
    foreach ($match in $printedPattern.Matches($text)) {
        if ($match.Groups['value'].Value -cmatch '[A-Z0-9]') { [void] $created.Add($match.Groups['value'].Value) }
    }

    $at = $text.IndexOf('2s.', [StringComparison]::Ordinal)
    while ($at -ge 0) {
        $window = $text.Substring($at, [Math]::Min($keyWindow, $text.Length - $at))
        $whole = $keyHerePattern.Match($window)
        if ($whole.Length -eq $keyWindow) { $whole = $keyHerePattern.Match($text, $at) }
        if ($whole.Success) { [void] $created.Add($whole.Value) }
        if (-not $whole.Success -or $whole.Value.Length - $whole.Value.LastIndexOf('.') -le $keySecretLength) {
            $joined = $keyHerePattern.Match($splitPattern.Replace($window, ''))
            if ($joined.Success -and (Test-Key $joined.Value)) {
                $length = $joined.Value.LastIndexOf('.') + 1 + $keySecretLength
                [void] $created.Add($joined.Value.Substring(0, [Math]::Min($length, $joined.Value.Length)))
            }
        }

        $at = $text.IndexOf('2s.', $at + 3, [StringComparison]::Ordinal)
    }
}

# Where the text has at least $minimumPart characters in a row that the secret has too: their start and their end. In a
# form that escapes the secret ($positions, Get-Position), its characters count and not those of the escapes:
# \u003C\u003E is two.
function Find-Part([string] $text, [string] $secret, [int[]] $positions) {
    for ($start = 0; $start + $blockLength -le $secret.Length; $start += $blockLength) {
        $block = $secret.Substring($start, $blockLength)
        $at = $text.IndexOf($block, [StringComparison]::Ordinal)
        while ($at -ge 0) {
            $from = $at
            $first = $start
            while ($from -gt 0 -and $first -gt 0 -and $text[$from - 1] -ceq $secret[$first - 1]) { $from--; $first-- }
            $to = $at + $blockLength
            $end = $start + $blockLength
            while ($to -lt $text.Length -and $end -lt $secret.Length -and $text[$to] -ceq $secret[$end]) { $to++; $end++ }
            $length = $null -eq $positions ? $end - $first : $positions[$end - 1] - $positions[$first] + 1
            if ($length -ge $minimumPart) { [System.ValueTuple]::Create($from, $to) }

            $at = $at + 1 -lt $text.Length ? $text.IndexOf($block, $at + 1, [StringComparison]::Ordinal) : -1
        }
    }
}

# The secrets whole first, then what is left of them. All parts are found before one is replaced: two forms of a secret
# match different lengths of the same place, and the longer one counts.
function Hide-Secret([string] $text, [string] $replacement = $mask) {
    foreach ($form in $script:forms) {
        $text = $text.Replace($form, $replacement, [StringComparison]::Ordinal)
    }

    $text = $keyPattern.Replace($text, $replacement)
    $text = $tokenPattern.Replace($text, $replacement)

    # In its place also one that is no secret elsewhere, or that a test wrote after the secrets were collected.
    $text = $printedPattern.Replace($text, {
            param($match)
            $match.Value.Substring(0, $match.Groups['value'].Index - $match.Index) + $replacement
        })
    $found = @(foreach ($part in $script:parts) { Find-Part $text $part.Form $part.Positions }) | Sort-Object -Property Item1
    if (-not $found) { return $text }

    $result = [System.Text.StringBuilder]::new()
    $done = 0
    foreach ($place in $found) {
        if ($place.Item1 -ge $done) {
            [void] $result.Append($text, $done, $place.Item1 - $done).Append($replacement)
        }

        $done = [Math]::Max($done, $place.Item2)
    }

    $result.Append($text, $done, $text.Length - $done).ToString()
}

if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
    Write-Host "There is no folder $Path, so nothing to mask."
    return
}

$folder = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $Path).ProviderPath)
$target = [System.IO.Path]::GetFullPath($Destination, $PWD.ProviderPath)
if (-not [System.IO.Path]::GetRelativePath($folder, $target).StartsWith('..', [StringComparison]::Ordinal)) {
    throw 'The destination is inside the folder of the results, where the tests could still write into it.'
}

if ((Test-Path -LiteralPath $target) -and @(Get-ChildItem -LiteralPath $target -Force).Count -gt 0) {
    throw "The destination $Destination is not empty, so it may hold files that nobody masked."
}

[void] [System.IO.Directory]::CreateDirectory($target)

# Hidden files too, no links, and no folder that cannot be listed (its files are not copied).
$options = [System.IO.EnumerationOptions]::new()
$options.RecurseSubdirectories = $true
$options.IgnoreInaccessible = $true
$options.AttributesToSkip = [System.IO.FileAttributes]::ReparsePoint
$all = @([System.IO.Directory]::EnumerateFiles($folder, '*', $options) | Sort-Object)
$patterns = @($Exclude | Where-Object { $_ }) + @(if (-not $KeepHtmlReport) { '*-report.html' })
$files = @($all | Where-Object {
        $name = [System.IO.Path]::GetFileName($_)
        @($patterns | Where-Object { $name -like $_ }).Count -eq 0
    })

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

# What the tests created, from all the files, as one file can have a whole key and another only a part of it. The files
# are read again below: they can be too large to keep.
$unreadable = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($file in $files) {
    try {
        Add-CreatedSecret (Read-ByteText $file) $secrets
    }
    catch {
        [void] $unreadable.Add($file)
    }
}

# The longest first, so a value that is part of another one does not leave the rest of it behind.
$script:forms = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$positionsOf = [System.Collections.Generic.Dictionary[string, int[]]]::new([StringComparer]::Ordinal)
foreach ($secret in $secrets) {
    foreach ($kind in (Get-FormByEscape $secret)) {
        foreach ($form in $kind.Forms) {
            # One without an escape counts every character, so it stays when another secret's form is the same text.
            $written = ConvertTo-ByteText $form
            $positions = Get-Position $written $kind.Escape
            if ($written.Length -ge $minimumPart -and ($null -eq $positions -or -not $positionsOf.ContainsKey($written))) {
                $positionsOf[$written] = $positions
            }

            foreach ($nested in (Get-Form $form)) { [void] $script:forms.Add((ConvertTo-ByteText $nested)) }
        }
    }
}

$script:forms = @($script:forms | Sort-Object -Property Length -Descending)
$script:parts = @($positionsOf.GetEnumerator() | ForEach-Object { @{ Form = $_.Key; Positions = $_.Value } })

$copied = 0
$masked = 0
foreach ($file in $files) {
    $name = [System.IO.Path]::GetRelativePath($folder, $file)
    $shown = $utf8.GetString($bytes.GetBytes((Hide-Secret (ConvertTo-ByteText $name) 'masked')))
    if ($unreadable.Contains($file)) {
        Write-Host "::warning::Not copied, as it cannot be read: $shown"
        continue
    }

    try {
        $text = Read-ByteText $file
    }
    catch {
        Write-Host "::warning::Not copied, as it cannot be read: $shown"
        continue
    }

    $result = Hide-Secret $text
    if (-not [string]::Equals($result, $text, [StringComparison]::Ordinal)) {
        $masked++
        Write-Host "Masked a secret in $shown"
    }

    # Two names with different secrets can become the same one.
    $copy = Join-Path $target $shown
    for ($number = 2; [System.IO.File]::Exists($copy); $number++) {
        $copy = Join-Path $target "$shown.$number"
    }

    [void] [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($copy))
    [System.IO.File]::WriteAllBytes($copy, $bytes.GetBytes($result))
    $copied++
}

Write-Host "$copied file(s) copied, $masked with a secret; $($all.Count - $files.Count) left out by name."

if ($Summary -and $env:GITHUB_STEP_SUMMARY) {
    $source = Join-Path $target $Summary
    if (Test-Path -LiteralPath $source -PathType Leaf) {
        $text = [System.IO.File]::ReadAllText($source, $utf8)
        if ($utf8.GetByteCount($text) -gt $maximumSummary) {
            # The start of it, up to the end of a line; a character has at most three bytes per UTF-16 unit.
            $start = [Math]::Min($text.Length, $maximumSummary)
            while ($utf8.GetByteCount($text.Substring(0, $start)) -gt $maximumSummary) { $start = [int] ($start * 0.9) }
            $end = $text.LastIndexOf("`n", $start - 1, [StringComparison]::Ordinal)
            $text = $text.Substring(0, $end -ge 0 ? $end + 1 : $start) +
                "`n**The rest is left out: GitHub shows a summary of at most 1 MiB. It is whole in $Summary of the artifact.**`n"
            Write-Host "::warning::The job summary was too long for GitHub and is cut."
        }

        [System.IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, $text, $utf8)
    }
}
