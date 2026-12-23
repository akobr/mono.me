#Requires -Version 7.4
# Pester 5 tests of Protect-TestResults.ps1, of mask-log.sed, and of the three workflows that run both (the last block).
# Every secret here is made up.
#
#   Import-Module Pester -MinimumVersion 5.5.0
#   $configuration = New-PesterConfiguration
#   $configuration.Run.Path = 'src/Platform/Automation.Shared/scripts/test'
#   $configuration.Output.Verbosity = 'Detailed'
#   Invoke-Pester -Configuration $configuration

BeforeDiscovery {
    # What a test creates in a line, and the line without it: for the script and for the filter of the log, which have the
    # same shapes.
    $esc = [char] 27
    $shapes = @(
        @{ Name = 'the key of a machine'; Line = "$esc[31mkey 2s.YWNtZTpiaWxsaW5n.Q7x9Lm2Vn4Rt8Zp1_-Kd3$esc[0m, end"; Masked = "$esc[31mkey ***$esc[0m, end" }
        @{ Name = 'a token'; Line = 'Bearer eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ1c2VyXzAxIn0.c2lnbmF0dXJl.'; Masked = 'Bearer ***.' }
        @{ Name = 'a client secret'; Line = 'Client secret:     cs8Q~FAKE.secret-0123456789'; Masked = 'Client secret:     ***' }
        @{ Name = 'a client secret in a color'; Line = "Client secret: $esc[38;2;1;2;3mcs8QFAKEsecret0123456789$esc[0m"; Masked = "Client secret: $esc[38;2;1;2;3m***$esc[0m" }
        @{ Name = 'a client secret under a label in a color, in JSON'; Line = '{"text":"\u001b[1mClient secret:\u001B[0m cs8QFAKEsecret0123456789\u001b[0m"}'; Masked = '{"text":"\u001b[1mClient secret:\u001B[0m ***\u001b[0m"}' }
        @{ Name = 'the password of a certificate'; Line = 'Certificate password: Zm9vYmFy+/Zm9vYmFy== end'; Masked = 'Certificate password: *** end' }
        @{ Name = 'a secret in JSON'; Line = '{ "AccessKey": "abcDEF0123456789", "Id": "a" }'; Masked = '{ "AccessKey": "***", "Id": "a" }' }
        @{ Name = 'a secret in JSON in colors'; Line = "$esc[34m`"AccessKey`"$esc[0m: $esc[33m`"abcDEF0123456789`"$esc[0m"; Masked = "$esc[34m`"AccessKey`"$esc[0m: $esc[33m`"***`"$esc[0m" }
        @{ Name = 'a secret in JSON inside JSON'; Line = '{"t":"\"ClientSecret\":\"abcDEF0123456789\""}'; Masked = '{"t":"\"ClientSecret\":\"***\""}' }
        @{ Name = 'a secret in JSON inside JSON of System.Text.Json'; Line = '\u0022ClientSecret\u0022: \u0022abcDEF0123456789\u0022'; Masked = '\u0022ClientSecret\u0022: \u0022***\u0022' }
        @{ Name = 'a secret in JSON inside XML'; Line = '&quot;RefreshToken&quot;: &quot;abcDEF0123456789&quot;'; Masked = '&quot;RefreshToken&quot;: &quot;***&quot;' }
        @{ Name = 'a client secret after a tab, in JSON'; Line = '{"text":"Client secret:\tcs8QFAKEsecret0123456789\n"}'; Masked = '{"text":"Client secret:\t***\n"}' }
        @{ Name = 'a client secret in a color, in JSON inside JSON'; Line = 'Client secret: \\u001b[33mcs8QFAKEsecret0123456789\\u001b[0m'; Masked = 'Client secret: \\u001b[33m***\\u001b[0m' }
        @{ Name = 'a secret in indented JSON inside JSON'; Line = '"{\n  \"AccessKey\":\n    \"abcDEF0123456789\"\n}"'; Masked = '"{\n  \"AccessKey\":\n    \"***\"\n}"' }
        @{ Name = 'a secret in JSON inside JSON inside XML'; Line = '\&quot;AccessKey\&quot;: \&quot;abcDEF0123456789\&quot;'; Masked = '\&quot;AccessKey\&quot;: \&quot;***\&quot;' }
        @{ Name = 'a secret in JSON inside HTML'; Line = '&#34;AccessToken&#34;: &#34;abcDEF0123456789&#34;'; Masked = '&#34;AccessToken&#34;: &#34;***&#34;' }
        @{ Name = 'nothing that only looks like one'; Line = 'format 2s.key-values.v1, Client secret: [see below], "AccessKey": "[see below]"'; Masked = 'format 2s.key-values.v1, Client secret: [see below], "AccessKey": "[see below]"' }
    )
}

BeforeAll {
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    $script:ScriptPath = Join-Path $PSScriptRoot '..' 'Protect-TestResults.ps1'
    $script:FilterPath = Join-Path $PSScriptRoot '..' 'mask-log.sed'
    $script:Utf8 = [System.Text.UTF8Encoding]::new($false)

    # Every character that some writer escapes: a quote, a backslash, the XML characters, + and `, and one outside ASCII.
    $script:Password = 'p"a\s&s<w>o''r+d`-é%1 end'
    # As long as a real one: the machine as base64url, and 43 characters of secret.
    $script:MachineKey = '2s.YWNtZTpiaWxsaW5nOmNpLW1hY2hpbmU.Q7x9Lm2Vn4Rt8Zp1_-Kd3Fh6Ty5Bw0Cq8Js7Gx4Nv2M'

    # Runs the script with the variables, which it removes again; returns what it printed. Each run has an empty
    # destination, $script:Masked.
    function Invoke-Script([hashtable] $Variables = @{}, [string] $Path = $script:Results, [string] $Summary, [string[]] $Exclude, [switch] $KeepHtmlReport) {
        $script:Masked = "$script:Results-masked-$([guid]::NewGuid().ToString('N'))"
        foreach ($name in $Variables.Keys) { Set-Item "env:$name" $Variables[$name] }
        try {
            $arguments = @{ Path = $Path; Destination = $script:Masked; KeepHtmlReport = $KeepHtmlReport }
            if ($Summary) { $arguments.Summary = $Summary }
            if ($Exclude) { $arguments.Exclude = $Exclude }
            (& $script:ScriptPath @arguments 6>&1 | Out-String)
        }
        finally {
            foreach ($name in $Variables.Keys) { Remove-Item "env:$name" -ErrorAction Ignore }
        }
    }

    function Write-Result([string] $Name, [string] $Text) {
        $file = Join-Path $script:Results $Name
        [void] [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($file))
        [System.IO.File]::WriteAllText($file, $Text, $script:Utf8)
        $file
    }

    # The masked copy of the file.
    function Read-Result([string] $Name) {
        [System.IO.File]::ReadAllText((Join-Path $script:Masked $Name), $script:Utf8)
    }
}

Describe 'Protect-TestResults' {
    BeforeEach {
        $script:Results = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        [void] [System.IO.Directory]::CreateDirectory($script:Results)
        $script:StepSummary = $env:GITHUB_STEP_SUMMARY
        $env:GITHUB_STEP_SUMMARY = $null
    }

    AfterEach {
        $env:GITHUB_STEP_SUMMARY = $script:StepSummary
    }

    It 'replaces a secret that is written <Name>' -ForEach @(
        @{ Name = 'as it is'; Write = { param($text) $text } }
        @{ Name = 'by System.Text.Json'; Write = { param($text) [System.Text.Json.JsonSerializer]::Serialize($text, [System.Text.Json.JsonSerializerOptions]::new()) } }
        @{ Name = 'by System.Text.Json with the relaxed encoder'; Write = {
                param($text)
                $options = [System.Text.Json.JsonSerializerOptions]::new()
                $options.Encoder = [System.Text.Encodings.Web.JavaScriptEncoder]::UnsafeRelaxedJsonEscaping
                [System.Text.Json.JsonSerializer]::Serialize($text, $options)
            }
        }
        @{ Name = 'as JSON with lower-case digits'; Write = { param($text) $text.Replace('\', '\\').Replace('"', '\"').Replace('é', '\u00e9') } }
        @{ Name = 'as the text of an XML element'; Write = { param($text) [System.Xml.Linq.XElement]::new('a', $text).ToString() } }
        @{ Name = 'as an XML attribute'; Write = { param($text) [System.Xml.Linq.XElement]::new('a', [System.Xml.Linq.XAttribute]::new('b', $text)).ToString() } }
        @{ Name = 'as XML with every entity'; Write = { param($text) [System.Security.SecurityElement]::Escape($text) } }
        @{ Name = 'as HTML'; Write = { param($text) [System.Net.WebUtility]::HtmlEncode($text) } }
        @{ Name = 'in a URL'; Write = { param($text) [uri]::EscapeDataString($text) } }
        @{ Name = 'in a form'; Write = { param($text) [System.Net.WebUtility]::UrlEncode($text) } }
        @{ Name = 'in a URL with lower-case digits'; Write = { param($text) [regex]::Replace([uri]::EscapeDataString($text), '%..', { param($match) $match.Value.ToLowerInvariant() }) } }
        # What encodeURIComponent and URLSearchParams give for this password.
        @{ Name = 'in a URL by JavaScript'; Write = { "p%22a%5Cs%26s%3Cw%3Eo'r%2Bd%60-%C3%A9%251%20end" } }
        @{ Name = 'in a form by JavaScript'; Write = { 'p%22a%5Cs%26s%3Cw%3Eo%27r%2Bd%60-%C3%A9%251+end' } }
        @{ Name = 'as JSON inside XML'; Write = { param($text) [System.Xml.Linq.XElement]::new('a', [System.Text.Json.JsonSerializer]::Serialize($text, [System.Text.Json.JsonSerializerOptions]::new())).ToString() } }
        @{ Name = 'as JSON inside JSON'; Write = {
                param($text)
                $options = [System.Text.Json.JsonSerializerOptions]::new()
                [System.Text.Json.JsonSerializer]::Serialize([System.Text.Json.JsonSerializer]::Serialize($text, $options), $options)
            }
        }
    ) {
        $written = & $Write $script:Password
        [void] (Write-Result 'artifacts/run/results.txt' "before|$written|after")

        $output = Invoke-Script @{ MASK_USER_0_PASSWORD = $script:Password }

        $text = Read-Result 'artifacts/run/results.txt'
        $text | Should -BeLike 'before|*`*`*`**|after'
        $text | Should -Not -BeLike '*s*' -Because 'nothing of the secret stays'
        $output | Should -Not -BeLike '*end*'
        $output | Should -BeLike '*Masked a secret in*results.txt*'
    }

    It 'replaces the longer of two secrets first, and the trimmed form of one with a line break' {
        [void] (Write-Result 'run.log' "one: correct-horse, two: correct-horse-battery, three: pasted-value.")

        [void] (Invoke-Script @{ MASK_A = 'correct-horse'; MASK_B = 'correct-horse-battery'; MASK_C = "pasted-value`n" })

        Read-Result 'run.log' | Should -Be 'one: ***, two: ***, three: ***.'
    }

    It 'replaces <Name> in a file' -ForEach $shapes {
        [void] (Write-Result 'run.log' $Line)

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be $Masked
    }

    # The lines of a failed Assert.That(text).IsEqualTo(other) of TUnit 1.78 with a long text, in the TRX report and in
    # the summary: about 50 characters around the difference, without the start of the key. The key is whole in another
    # file here. When the suite masked every whole one, the library hides the part itself (Scope.RedactFailure).
    It 'replaces the part of a secret that an assertion shows' {
        [void] (Write-Result 'artifacts/a/sform-1.txt' "API key: $script:MachineKey")
        [void] (Write-Result 'report.trx' "  but found &quot;hpbmU.Q7x9Lm2Vn4Rt8Zp1_-Kd3Fh6Ty5Bw0Cq8Js7Gx4Nv…&quot; which differs at index 90")
        [void] (Write-Result 'summary.md' "er ada and the password $($script:Password.Substring(0, 14).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;'))…")

        [void] (Invoke-Script @{ MASK_USER_0_PASSWORD = $script:Password })

        Read-Result 'report.trx' | Should -Be '  but found &quot;***…&quot; which differs at index 90'
        Read-Result 'summary.md' | Should -Be 'er ada and the password ***…'
    }

    It 'keeps a text that shares fewer than 12 characters with a secret' {
        [void] (Write-Result 'run.log' 'correct-hor, horse-batte, battery-sta, correct-horse')

        [void] (Invoke-Script @{ MASK_A = 'correct-horse-battery-staple' })

        Read-Result 'run.log' | Should -Be 'correct-hor, horse-batte, battery-sta, ***'
    }

    It 'replaces a key that <Name> splits, which no file has whole' -ForEach @(
        @{ Name = 'a color'; Split = "$([char] 27)[1;32m" }
        @{ Name = 'a line break'; Split = "`r`n   " }
        @{ Name = 'a line break in JSON'; Split = '\r\n' }
        @{ Name = 'a line break with an indent in JSON'; Split = '\n    ' }
        @{ Name = 'a line break with a tab in JSON inside JSON'; Split = '\\n\\t' }
        @{ Name = 'a color in JSON inside JSON'; Split = '\\u001b[0m' }
    ) {
        [void] (Write-Result 'machine.txt' "a $($script:MachineKey.Insert(20, $Split)) b")
        [void] (Write-Result 'secret.txt' "a $($script:MachineKey.Insert(60, $Split)) b")

        [void] (Invoke-Script)

        foreach ($name in 'machine.txt', 'secret.txt') {
            $text = Read-Result $name
            for ($start = 35; $start + 12 -le $script:MachineKey.Length; $start++) {
                $text.Contains($script:MachineKey.Substring($start, 12)) | Should -BeFalse -Because $name
            }
        }
    }

    It 'replaces the key of a machine that nobody registered, also right after a color code' {
        [void] (Write-Result 'run.log' "code: $script:MachineKey`n$([char] 27)[32m$script:MachineKey$([char] 27)[0m`nSTORYTELLER_API_KEY=$script:MachineKey")
        [void] (Write-Result 'output.json' "{ `"header`": `"ApiKey $script:MachineKey`" }")

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be "code: ***`n$([char] 27)[32m***$([char] 27)[0m`nSTORYTELLER_API_KEY=***"
        Read-Result 'output.json' | Should -Be '{ "header": "ApiKey ***" }'
    }

    It 'replaces a token, and what sform printed as a secret wherever else it is' {
        $token = 'eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ1c2VyXzAxIn0.c2lnbmF0dXJlLW9mLXRoZS10b2tlbg'
        [void] (Write-Result 'run.log' "Bearer $token. Expected cs8Q~FAKE.secret-0123456789 but found Zm9vYmFy+/Zm9vYmFy==")
        [void] (Write-Result 'artifacts/a/sform-1.txt' "Client secret:        cs8Q~FAKE.secret-0123456789`nCertificate password: Zm9vYmFy+/Zm9vYmFy==")
        [void] (Write-Result 'artifacts/b/output.json' '{ "text": "{\u0022RefreshToken\u0022: \u0022abcDEF0123456789\u0022}", "raw": "abcDEF0123456789" }')
        [void] (Write-Result 'artifacts/c/sform-1.txt' 'Client secret: [see below]')

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be 'Bearer ***. Expected *** but found ***'
        Read-Result 'artifacts/a/sform-1.txt' | Should -Be "Client secret:        ***`nCertificate password: ***"
        Read-Result 'artifacts/b/output.json' | Should -Be '{ "text": "{\u0022RefreshToken\u0022: \u0022***\u0022}", "raw": "***" }'
        Read-Result 'artifacts/c/sform-1.txt' | Should -Be 'Client secret: [see below]'
    }

    It 'keeps what only looks like a key, also at the end of a line' {
        $text = "format 2s.key-values.v1, domain 2s.platform, 2s.project-settings.v1, took 42s.`n" +
            "Exported as 2s.key-values.v1`nImported: 3 created`nwithin 12s.`nMicrosoft.Playwright.PlaywrightException"
        [void] (Write-Result 'run.log' $text)

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be $text
    }

    It 'replaces a word in the place of a secret there only' {
        [void] (Write-Result 'run.log' "Client secret: authentication failed`nauthentication is on")

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be "Client secret: *** failed`nauthentication is on"
    }

    # The \u003C\u003E of a password with <> has 12 characters and is two of the secret's.
    It 'counts the characters of a secret in a part, not those of their escapes' {
        $secret = 'correct<>horse"''battery'
        [void] (Write-Result 'report.json' '"HookTimeoutHelper.\u003C\u003Ec__DisplayClass3_0", "correct\u003C\u003Ehor", "correct\u003C\u003Ehors"')

        [void] (Invoke-Script @{ MASK_A = $secret })

        Read-Result 'report.json' | Should -Be '"HookTimeoutHelper.\u003C\u003Ec__DisplayClass3_0", "***", "***"'
    }

    # The password's own \4 and %12 are two and three of its characters, where JSON and a URL would write one.
    It 'replaces each part of a password with a backslash and a percent sign, written <Name>' -ForEach @(
        @{ Name = 'as it is'; Write = { param($text) $text } }
        @{ Name = 'as XML'; Write = { param($text) [System.Security.SecurityElement]::Escape($text) } }
        @{ Name = 'as JSON'; Write = { param($text) $text.Replace('\', '\\').Replace('"', '\"') } }
        @{ Name = 'as JSON with every escape'; Write = { param($text) [System.Text.Json.JsonEncodedText]::Encode($text).ToString() } }
        @{ Name = 'in a URL'; Write = { param($text) [uri]::EscapeDataString($text) } }
    ) {
        $secret = 'Kq\7w&Zp\4r"Tn\9x<%12Cd%34\2vB'
        $parts = @(for ($start = 0; $start + 12 -le $secret.Length; $start++) { & $Write $secret.Substring($start, 12) })
        [void] (Write-Result 'run.log' ($parts -join "`n"))

        [void] (Invoke-Script @{ MASK_A = $secret })

        Read-Result 'run.log' | Should -Be ((@('***') * $parts.Count) -join "`n")
    }

    # A search of the whole file at every place took minutes.
    It 'masks a large file with many texts that look like the start of a key in seconds' {
        $line = "Exported the pairs as 2s.key-values.v1 in 42s. $('.' * 200)`n"
        [void] (Write-Result 'run.log' "$($line * 8000)$script:MachineKey")
        $watch = [System.Diagnostics.Stopwatch]::StartNew()

        [void] (Invoke-Script)

        $watch.Elapsed.TotalSeconds | Should -BeLessThan 30
        Read-Result 'run.log' | Should -Be "$($line * 8000)***"
    }

    It 'replaces a key that is longer than the search for its end' {
        $key = "2s.YWNtZTpiaWxsaW5n.$('aB3_' * 400)"
        [void] (Write-Result 'run.log' "a $key b")

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be 'a *** b'
    }

    It 'masks a file that ends in the middle of a character or is no text, and changes no other byte' {
        $file = Join-Path $script:Results 'run.log'
        $before = [byte[]] (0, 255, 254, 0xC3)
        $after = [byte[]] (0x80, 13, 10, 0xE2, 0x82)
        [System.IO.File]::WriteAllBytes($file, [byte[]] ($before + $script:Utf8.GetBytes('pässword-1') + $after))

        [void] (Invoke-Script @{ MASK_A = 'pässword-1' })

        [System.IO.File]::ReadAllBytes((Join-Path $script:Masked 'run.log')) | Should -Be ([byte[]] ($before + $script:Utf8.GetBytes('***') + $after))
    }

    It 'copies a file without a secret as it is' {
        $file = Join-Path $script:Results 'failure.png'
        $content = [byte[]]::new(65536)
        [System.Random]::new(42).NextBytes($content)
        [System.IO.File]::WriteAllBytes($file, $content)

        [void] (Invoke-Script @{ MASK_A = 'secret-1' })

        (Get-FileHash (Join-Path $script:Masked 'failure.png')).Hash | Should -Be (Get-FileHash $file).Hash
    }

    # GitHub ends the shell of a cancelled step, not the tests: what they write later must not reach the upload.
    It 'changes nothing in the results, and copies nothing that the tests write later' {
        [void] (Write-Result 'run.log' 'secret-1')

        [void] (Invoke-Script @{ MASK_A = 'secret-1' })
        [void] (Write-Result 'run.log' 'secret-1, and more')
        [void] (Write-Result 'late/trace.zip' 'secret-1')

        Read-Result 'run.log' | Should -Be '***'
        @(Get-ChildItem $script:Masked -Recurse -File).Name | Should -Be 'run.log'
    }

    It 'copies a file that the tests still write into' {
        $file = Write-Result 'results.jsonl' "secret-1`n"
        $open = [System.IO.File]::Open($file, 'Append', 'Write', 'Read')
        try {
            [void] (Invoke-Script @{ MASK_A = 'secret-1' })
        }
        finally {
            $open.Dispose()
        }

        Read-Result 'results.jsonl' | Should -Be "***`n"
    }

    It 'refuses a destination that has files, and one inside the results' {
        [void] (Write-Result 'run.log' 'secret-1')
        $used = "$script:Results-used"
        [void] [System.IO.Directory]::CreateDirectory($used)
        [System.IO.File]::WriteAllText((Join-Path $used 'old.txt'), 'old')

        { & $script:ScriptPath -Path $script:Results -Destination $used 6> $null } | Should -Throw '*not empty*'
        { & $script:ScriptPath -Path $script:Results -Destination (Join-Path $script:Results 'masked') 6> $null } | Should -Throw '*inside the folder*'
        Join-Path $script:Results 'masked' | Should -Not -Exist
    }

    It 'leaves out the files by their names, also the numbered copies of the TRX report' {
        foreach ($name in 'a/trace.zip', 'a/output.json', 'run/In/m/trace_1.zip', 'run/In/m/output_1.json') { [void] (Write-Result $name 'x') }
        foreach ($name in 'a/input.json', 'output-diff.json', 'run.log') { [void] (Write-Result $name 'x') }

        Invoke-Script -Exclude '*.zip', 'output.json', 'output_*.json' | Should -BeLike '*3 file(s) copied, 0 with a secret; 4 left out by name.*'

        @(Get-ChildItem $script:Masked -Recurse -File | Sort-Object Name).Name | Should -Be 'input.json', 'output-diff.json', 'run.log'
    }

    It "leaves out TUnit's HTML report and its copy, and no other HTML" {
        [void] (Write-Result '42.Platform.Journeys.AutomationTests-linux-net10.0-report.html' '<html>')
        [void] (Write-Result 'user_machine_2026/In/machine/42.Platform.Journeys.AutomationTests-linux-net10.0-report.html' '<html>')
        [void] (Write-Result 'artifacts/page.html' '<html>')

        [void] (Invoke-Script)

        @(Get-ChildItem $script:Masked -Recurse -File).Name | Should -Be 'page.html'
    }

    It "copies TUnit's HTML report of a run without a secret with -KeepHtmlReport" {
        [void] (Write-Result '42.Platform.UI.Admin.AutomationTests-linux-net10.0-report.html' '<html>')

        [void] (Invoke-Script -KeepHtmlReport)

        Join-Path $script:Masked '42.Platform.UI.Admin.AutomationTests-linux-net10.0-report.html' | Should -Exist
    }

    It 'replaces a secret in the name of a file or a folder, and does not print it' {
        [void] (Write-Result "Test($script:MachineKey)/a.txt" 'a')
        [void] (Write-Result "secret-1.txt" 'one')
        [void] (Write-Result "secret-2.txt" 'secret-2')

        $output = Invoke-Script @{ MASK_A = 'secret-1'; MASK_B = 'secret-2' }

        Read-Result 'Test(masked)/a.txt' | Should -Be 'a'
        Read-Result 'masked.txt' | Should -Be 'one'
        Read-Result 'masked.txt.2' | Should -Be '***'
        $output | Should -Not -Match 'secret-|Q7x9'
    }

    It 'follows no link' {
        $outside = "$script:Results-outside"
        [void] [System.IO.Directory]::CreateDirectory($outside)
        [System.IO.File]::WriteAllText((Join-Path $outside 'state.json'), 'x')
        try {
            [void] [System.IO.Directory]::CreateSymbolicLink((Join-Path $script:Results 'folder'), $outside)
            [void] [System.IO.File]::CreateSymbolicLink((Join-Path $script:Results 'file.json'), (Join-Path $outside 'state.json'))
        }
        catch [System.IO.IOException] {
            Set-ItResult -Skipped -Because 'this account may not create links on Windows'
            return
        }

        [void] (Write-Result 'run.log' 'a')

        [void] (Invoke-Script)

        @(Get-ChildItem $script:Masked -Recurse -Force).Name | Should -Be 'run.log'
    }

    It 'masks hidden files and names with brackets' {
        [void] (Write-Result '.hidden/[case].json' 'secret-1')

        [void] (Invoke-Script @{ MASK_A = 'secret-1' })

        [System.IO.File]::ReadAllText((Join-Path $script:Masked '.hidden' '[case].json')) | Should -Be '***'
    }

    It 'leaves a value of fewer than 4 characters and warns with its name only' {
        [void] (Write-Result 'run.log' 'abc')

        $output = Invoke-Script @{ MASK_SHORT = 'abc'; MASK_EMPTY = '' }

        Read-Result 'run.log' | Should -Be 'abc'
        $output | Should -BeLike '*::warning::MASK_SHORT has fewer than 4 characters*'
        $output | Should -Not -BeLike '*abc*'
    }

    It 'does not copy a file it cannot read, and names it' {
        $file = Write-Result 'locked.log' 'secret-1'
        [void] (Write-Result 'run.log' 'secret-1')
        if ($IsWindows) {
            # An open file without sharing cannot be read.
            $open = [System.IO.File]::Open($file, 'Open', 'Read', 'None')
            try {
                $output = Invoke-Script @{ MASK_A = 'secret-1' }
            }
            finally {
                $open.Dispose()
            }
        }
        elseif ((id -u) -ne 0) {
            chmod 000 $file
            $output = Invoke-Script @{ MASK_A = 'secret-1' }
        }
        else {
            Set-ItResult -Skipped -Because 'root may read every file'
            return
        }

        $output | Should -BeLike '*::warning::Not copied, as it cannot be read: locked.log*'
        @(Get-ChildItem $script:Masked -Recurse -File).Name | Should -Be 'run.log'
        Read-Result 'run.log' | Should -Be '***'
    }

    It 'fails when a copy cannot be written' {
        [void] (Write-Result 'run.log' 'secret-1')
        $blocked = "$script:Results-blocked"
        [System.IO.File]::WriteAllText($blocked, 'a file where the folder would be')

        { & $script:ScriptPath -Path $script:Results -Destination (Join-Path $blocked 'masked') 6> $null } | Should -Throw
    }

    It 'has nothing to do without the folder' {
        Invoke-Script -Path (Join-Path $script:Results 'missing') -Summary 'summary.md' | Should -BeLike '*nothing to mask*'
    }

    It 'appends the masked summary to the job summary' {
        $env:GITHUB_STEP_SUMMARY = Join-Path $script:Results '..' "step-$([guid]::NewGuid().ToString('N')).md"
        [System.IO.File]::WriteAllText($env:GITHUB_STEP_SUMMARY, "# First`n")
        [void] (Write-Result 'summary.md' "Failed: secret-1, $script:MachineKey, é`n")

        [void] (Invoke-Script @{ MASK_A = 'secret-1' } -Summary 'summary.md')

        [System.IO.File]::ReadAllText($env:GITHUB_STEP_SUMMARY) | Should -Be "# First`nFailed: ***, ***, é`n"
    }

    It 'cuts a job summary that GitHub would drop' {
        $env:GITHUB_STEP_SUMMARY = Join-Path $script:Results '..' "step-$([guid]::NewGuid().ToString('N')).md"
        $line = "| é | $('x' * 90) |`n"
        [void] (Write-Result 'summary.md' ("# Start`n" + $line * 12000))

        Invoke-Script -Summary 'summary.md' | Should -BeLike '*::warning::The job summary was too long*'

        $summary = [System.IO.File]::ReadAllText($env:GITHUB_STEP_SUMMARY)
        (Get-Item $env:GITHUB_STEP_SUMMARY).Length | Should -BeLessThan (1024 * 1024)
        (Get-Item $env:GITHUB_STEP_SUMMARY).Length | Should -BeGreaterThan (800 * 1024)
        $summary | Should -BeLike "# Start*"
        $summary.TrimEnd() -split "`n" | Select-Object -Last 1 | Should -BeLike '`*`*The rest is left out*'
        ($summary -split "`n")[-4] | Should -Be $line.TrimEnd() -Because 'it ends with a whole line'
    }

    It 'writes no job summary when the run wrote none' {
        $env:GITHUB_STEP_SUMMARY = Join-Path $script:Results '..' "step-$([guid]::NewGuid().ToString('N')).md"
        [void] (Write-Result 'run.log' 'secret-1')

        [void] (Invoke-Script @{ MASK_A = 'secret-1' } -Summary 'summary.md')

        $env:GITHUB_STEP_SUMMARY | Should -Not -Exist
    }
}

Describe 'mask-log.sed' {
    BeforeAll {
        # GNU sed, as on the runner and in the image; Git for Windows has it too.
        $script:Sed = @(Get-Command 'sed', "$env:ProgramFiles/Git/usr/bin/sed.exe" -ErrorAction Ignore)[0]
    }

    It 'masks <Name> in a line of the log' -ForEach $shapes {
        if (-not $script:Sed) {
            Set-ItResult -Skipped -Because 'there is no sed'
            return
        }

        $file = Join-Path $TestDrive "$([guid]::NewGuid().ToString('N')).log"
        [System.IO.File]::WriteAllText($file, "$Line`n")

        (& $script:Sed.Source -uE -f $script:FilterPath $file) -join "`n" | Should -Be $Masked
    }

    It 'has the shapes of the script' {
        $source = [System.IO.File]::ReadAllText($script:ScriptPath)
        $filter = [System.IO.File]::ReadAllText($script:FilterPath)

        foreach ($name in 'keyPattern', 'tokenPattern') {
            $shape = [regex]::Match($source, "$name = \[regex\]::new\('([^']+)'").Groups[1].Value
            $shape | Should -Not -BeNullOrEmpty
            $filter | Should -Match "(?m)^$([regex]::Escape("s/$shape/***/g"))`r?$"
        }

        foreach ($name in 'AccessKey', 'ClientSecret', 'CertificatePassword', 'AccessToken', 'RefreshToken', 'Client secret', 'Certificate password') {
            $source | Should -Match "[|(:]$name[|)]"
            $filter | Should -Match "[|(:]$name[|)]"
        }
    }
}

# The order that makes the masking hold: every secret of the step Run is a MASK_* of the step after it, nothing but that
# step writes the suite's results into the job summary, and only its masked copy is uploaded.
Describe 'The workflow <_>' -ForEach @(
    'Platform.UI.Admin.AutomationTests.yml'
    'Platform.Cli.AutomationTests.yml'
    'Platform.Journeys.AutomationTests.yml'
) {
    BeforeAll {
        $root = Join-Path $PSScriptRoot '..' '..' '..' '..' '..'
        $script:Yaml = [System.IO.File]::ReadAllText((Join-Path $root '.github' 'workflows' $_)).Replace("`r`n", "`n")

        # The steps of the job by their name (or what they use), each with its own lines and without its comments.
        $script:Steps = [ordered]@{}
        $body = ($script:Yaml -split "(?m)^    steps:`n", 2)[1]
        foreach ($step in ($body -split '(?m)^      - ' | Select-Object -Skip 1)) {
            $lines = @($step -split "`n" | Where-Object { $_ -notmatch '^\s*#' })
            $script:Steps[($lines[0] -replace '^(name|uses): ', '')] = $lines -join "`n"
        }

        $script:Names = @($script:Steps.Keys)
        $script:Mask = $script:Steps['Mask the secrets in the results']
    }

    It 'masks in a step of its own, also after a failed or cancelled run, and fails the job when it cannot' {
        $script:Mask | Should -Not -BeNullOrEmpty
        $script:Mask | Should -Match '(?m)^        id: mask$'
        $script:Mask | Should -Match "(?m)^        if: always\(\) && steps\.run\.outcome && steps\.run\.outcome != 'skipped'$"
        $script:Mask | Should -Match '(?m)^        shell: pwsh$'
        $script:Mask | Should -Not -Match 'continue-on-error'
        $script:Mask | Should -Match 'Automation\.Shared/scripts/Protect-TestResults\.ps1 -Path \$env:RESULTS_DIR -Destination \$env:MASKED_DIR `\n +-Exclude \$private -Summary summary\.md'
        $script:Steps['Run'] | Should -Match '(?m)^        id: run$'
        $script:Names.IndexOf('Mask the secrets in the results') | Should -Be ($script:Names.IndexOf('Run') + 1)
    }

    # A run against the admin UI's mock has a fake user and fixtures, so it keeps its traces and its pages, and TUnit's
    # HTML report unless it has the key of Testiny.
    It 'keeps out of the artifact what cannot be masked' {
        $private = [regex]::Match($script:Mask, "(?s)\`$private = (?<mock>\`$isMock \? @\(\) : )?@\((?<names>[^)]+)\)")
        $names = @([regex]::Matches($private.Groups['names'].Value, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value })

        # The whole list, so nobody takes a name out without a word here. A switch changes $_.
        $workflow = $_
        $recording = 'recording.*', 'recording_*', 'chapters.vtt', 'chapters_*.vtt', 'timeline.json', 'timeline_*.json',
            'review.json', 'review_*.json', 'reviews.jsonl', 'reviews_*.jsonl'
        $expected = switch ($workflow) {
            'Platform.UI.Admin.AutomationTests.yml' { @('*.zip', 'output.json', 'output_*.json', '*.webm') + $recording }
            'Platform.Cli.AutomationTests.yml' { @('*.zip') + $recording }
            'Platform.Journeys.AutomationTests.yml' { @('*.zip', '*.webm') + $recording }
        }
        $names | Should -Be $expected

        if ($workflow -eq 'Platform.UI.Admin.AutomationTests.yml') {
            $private.Groups['mock'].Success | Should -BeTrue
            $script:Yaml | Should -Match '(?m)^      USE_MOCK_UI: \$\{\{ inputs\.use_mock_ui \}\}$'
            $script:Yaml | Should -Match '(?m)^      REPORT_TESTINY: \$\{\{ inputs\.report_testiny \}\}$'
            [regex]::Matches($script:Yaml, '\b(USE_MOCK_UI|REPORT_TESTINY)\s*[:=]').Count | Should -Be 2 -Because 'nothing sets them again'
            $script:Mask | Should -Match "(?m)^          \`$isMock = \`$env:USE_MOCK_UI -eq 'true'$"
            $script:Mask | Should -Match "-KeepHtmlReport:\(\`$isMock -and \`$env:REPORT_TESTINY -ne 'true'\)"
        }
        else {
            $private.Groups['mock'].Success | Should -BeFalse
            $script:Mask | Should -Not -Match 'KeepHtmlReport'

            # The snapshots of the pages would be in a journey's output.json, which the artifact has.
            if ($workflow -eq 'Platform.Journeys.AutomationTests.yml') {
                $script:Steps['Run'] | Should -Match '(?m)^          export UITESTS_Output__AriaSnapshots=false$'
            }
        }
    }

    # By the whole expression: a secret that the run gets on another condition than the masking would go unmasked.
    It 'gives the masking every secret of the run, on the same condition' {
        $ofRun = @([regex]::Matches($script:Steps['Run'], '(?m)^          CI_(\w+): (.*secrets\..*)$') | ForEach-Object { "$($_.Groups[1].Value): $($_.Groups[2].Value)" })
        $ofMask = @([regex]::Matches($script:Mask, '(?m)^          MASK_(\w+): (.*)$') | ForEach-Object { "$($_.Groups[1].Value): $($_.Groups[2].Value)" })

        $ofRun.Count | Should -BeGreaterThan 7
        $ofMask | Should -Be $ofRun
        [regex]::Matches($script:Steps['Run'], '\bsecrets\.').Count | Should -Be $ofRun.Count -Because 'each secret is a CI_* variable'

        # Outside of the comments, the two steps and the declaration of a reusable workflow, nothing names a secret.
        $rest = @($script:Yaml -split "`n" | Where-Object { $_ -notmatch '^\s*#' }) -join "`n"
        [regex]::Matches($rest, '\bsecrets\.').Count | Should -Be ($ofRun.Count + $ofMask.Count)
        $rest | Should -Not -Match 'toJSON\(secrets|secrets\['
    }

    It 'uploads only the masked copy' {
        $uploads = @($script:Names | Where-Object { $script:Steps[$_] -match 'uses: actions/upload-artifact@' })

        $uploads.Count | Should -Be 1
        $script:Steps[$uploads[0]] | Should -Match "(?m)^        if: \(failure\(\) \|\| cancelled\(\)\) && steps\.mask\.outcome == 'success'$"
        $script:Steps[$uploads[0]] | Should -Match '(?m)^          path: \$\{\{ env\.MASKED_DIR \}\}$'
        $script:Names.IndexOf($uploads[0]) | Should -BeGreaterThan $script:Names.IndexOf('Mask the secrets in the results')

        # Nothing but the masking writes into the copy, and no later step reads the results themselves.
        $folder = [regex]::Match($script:Yaml, '(?m)^  RESULTS_DIR: (\S+)$').Groups[1].Value
        $folder | Should -Not -BeNullOrEmpty
        $script:Yaml | Should -Match "(?m)^  MASKED_DIR: $([regex]::Escape($folder))-masked$"
        foreach ($name in $script:Names) {
            $position = $script:Names.IndexOf($name) - $script:Names.IndexOf('Mask the secrets in the results')
            if ($position -lt 0) { $script:Steps[$name] | Should -Not -Match 'MASKED_DIR' -Because "'$name' is before the masking" }
            if ($position -gt 0) {
                $script:Steps[$name] | Should -Not -Match 'RESULTS_DIR' -Because "'$name' is after the masking"
                $script:Steps[$name] | Should -Not -Match "TestResults(?!/[\w-]+-masked\b)" -Because "'$name' is after the masking"
            }
        }
    }

    It "switches TUnit's HTML report off while the run has a secret" {
        $script:Yaml | Should -Match "(?m)^      TUNIT_DISABLE_HTML_REPORTER: ('true'|\`$\{\{ !inputs\.use_mock_ui \|\| inputs\.report_testiny \}\})$"
    }

    It "keeps the run's summary for the masking, and a machine's credentials out of the log" {
        $run = $script:Steps['Run']

        # The export comes before anything that writes into the summary.
        $export = $run.IndexOf('export GITHUB_STEP_SUMMARY="$results/summary.md"', [StringComparison]::Ordinal)
        $export | Should -BeGreaterThan 0
        $run.IndexOf('GITHUB_STEP_SUMMARY', [StringComparison]::Ordinal) | Should -Be ($export + 'export '.Length)
        $run.IndexOf('dotnet run', [StringComparison]::Ordinal) | Should -BeGreaterThan $export

        # Every run of the tests goes through the filter, and the exit code stays that of the tests.
        $run | Should -Match ([regex]::Escape('mask_keys() {') + '\n +' + [regex]::Escape('sed -uE -f src/Platform/Automation.Shared/scripts/mask-log.sed') + '\n')
        [regex]::Matches($run, '(?s)dotnet run .*?\n(?!\s+\|)').Count | Should -Be ([regex]::Matches($run, '(?s)dotnet run [^|]*?\| mask_keys\b').Count)
        $run | Should -Match ([regex]::Escape('"${arguments[@]}" 2>&1 | mask_keys | tee "$results/run.log"') + '\n\s+code=\$\{PIPESTATUS\[0\]\}')
    }
}
