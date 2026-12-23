#Requires -Version 7.4
# Pester 5 tests of Protect-TestResults.ps1, and of the three workflows that run it (the last block). Every secret here is
# made up.
#
#   Import-Module Pester -MinimumVersion 5.5.0
#   $configuration = New-PesterConfiguration
#   $configuration.Run.Path = 'src/Platform/Automation.Shared/scripts/test'
#   $configuration.Output.Verbosity = 'Detailed'
#   Invoke-Pester -Configuration $configuration

BeforeAll {
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    $script:ScriptPath = Join-Path $PSScriptRoot '..' 'Protect-TestResults.ps1'
    $script:Utf8 = [System.Text.UTF8Encoding]::new($false)

    # Every character that some writer escapes: a quote, a backslash, the XML characters, + and `, and one outside ASCII.
    $script:Password = 'p"a\s&s<w>o''r+d`-é%1 end'
    $script:MachineKey = '2s.YWNtZTpiaWxsaW5nOmNpLW1hY2hpbmU.Q7x9Lm2Vn4Rt8Zp1_-Kd3Fh6'

    # Runs the script with the variables, which it removes again; returns what it printed.
    function Invoke-Script([hashtable] $Variables = @{}, [string] $Path = $script:Results, [string] $Summary) {
        foreach ($name in $Variables.Keys) { Set-Item "env:$name" $Variables[$name] }
        try {
            $arguments = @{ Path = $Path }
            if ($Summary) { $arguments.Summary = $Summary }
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

    function Read-Result([string] $Name) {
        [System.IO.File]::ReadAllText((Join-Path $script:Results $Name), $script:Utf8)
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

    It 'replaces the key of a machine that nobody registered, also right after a color code' {
        [void] (Write-Result 'run.log' "code: $script:MachineKey`n$([char] 27)[32m$script:MachineKey$([char] 27)[0m`nSTORYTELLER_API_KEY=$script:MachineKey")
        [void] (Write-Result 'output.json' "{ `"header`": `"ApiKey $script:MachineKey`" }")

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be "code: ***`n$([char] 27)[32m***$([char] 27)[0m`nSTORYTELLER_API_KEY=***"
        Read-Result 'output.json' | Should -Be '{ "header": "ApiKey ***" }'
    }

    It 'keeps what only looks like a key' {
        $text = 'format 2s.key-values.v1, domain 2s.platform, 2s.project-settings.v1, took 42s.'
        [void] (Write-Result 'run.log' $text)

        [void] (Invoke-Script)

        Read-Result 'run.log' | Should -Be $text
    }

    It 'masks a file that ends in the middle of a character or is no text, and changes no other byte' {
        $file = Join-Path $script:Results 'run.log'
        $before = [byte[]] (0, 255, 254, 0xC3)
        $after = [byte[]] (0x80, 13, 10, 0xE2, 0x82)
        [System.IO.File]::WriteAllBytes($file, [byte[]] ($before + $script:Utf8.GetBytes('pässword-1') + $after))

        [void] (Invoke-Script @{ MASK_A = 'pässword-1' })

        [System.IO.File]::ReadAllBytes($file) | Should -Be ([byte[]] ($before + $script:Utf8.GetBytes('***') + $after))
    }

    It 'does not write a file without a secret' {
        $file = Write-Result 'plan.json' '{ "schema": "plan" }'
        [System.IO.File]::SetLastWriteTimeUtc($file, [datetime]::new(2020, 6, 1))

        [void] (Invoke-Script @{ MASK_A = 'secret-1' })

        [System.IO.File]::GetLastWriteTimeUtc($file).Year | Should -Be 2020
    }

    It "deletes TUnit's HTML report and its copy, and no other HTML" {
        $report = Write-Result '42.Platform.Journeys.AutomationTests-linux-net10.0-report.html' '<html>'
        $copy = Write-Result 'user_machine_2026/In/machine/42.Platform.Journeys.AutomationTests-linux-net10.0-report.html' '<html>'
        $page = Write-Result 'artifacts/page.html' '<html>'

        [void] (Invoke-Script)

        $report | Should -Not -Exist
        $copy | Should -Not -Exist
        $page | Should -Exist
    }

    It "keeps TUnit's HTML report of a run without a secret with -KeepHtmlReport" {
        $report = Write-Result '42.Platform.UI.Admin.AutomationTests-linux-net10.0-report.html' '<html>'

        & $script:ScriptPath -Path $script:Results -KeepHtmlReport 6> $null

        $report | Should -Exist
    }

    It 'masks hidden files and names with brackets' {
        [void] (Write-Result '.hidden/[case].json' 'secret-1')

        [void] (Invoke-Script @{ MASK_A = 'secret-1' })

        [System.IO.File]::ReadAllText((Join-Path $script:Results '.hidden' '[case].json')) | Should -Be '***'
    }

    It 'leaves a value of fewer than 4 characters and warns with its name only' {
        [void] (Write-Result 'run.log' 'abc')

        $output = Invoke-Script @{ MASK_SHORT = 'abc'; MASK_EMPTY = '' }

        Read-Result 'run.log' | Should -Be 'abc'
        $output | Should -BeLike '*::warning::MASK_SHORT has fewer than 4 characters*'
        $output | Should -Not -BeLike '*abc*'
    }

    It 'fails when a file can be neither masked nor deleted, and names a deleted one' {
        $file = Write-Result 'run.log' 'secret-1'
        if ($IsWindows) {
            # An open file without sharing can be neither read nor deleted.
            $open = [System.IO.File]::Open($file, 'Open', 'Read', 'None')
            try {
                { Invoke-Script @{ MASK_A = 'secret-1' } } | Should -Throw
            }
            finally {
                $open.Dispose()
            }

            # A read-only file can be read but not written; .NET does not delete it on Windows either.
            [System.IO.File]::SetAttributes($file, 'ReadOnly')
            { Invoke-Script @{ MASK_A = 'secret-1' } } | Should -Throw
            [System.IO.File]::SetAttributes($file, 'Normal')
        }
        elseif ((id -u) -ne 0) {
            chmod 000 $file
            Invoke-Script @{ MASK_A = 'secret-1' } | Should -BeLike '*Deleted*run.log*cannot be masked*'
            $file | Should -Not -Exist

            $file = Write-Result 'locked/run.log' 'secret-1'
            chmod 400 $file
            chmod 500 (Split-Path $file)
            { Invoke-Script @{ MASK_A = 'secret-1' } } | Should -Throw
            chmod 700 (Split-Path $file)
        }
        else {
            Set-ItResult -Skipped -Because 'root may read and write every file'
        }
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

    It 'writes no job summary when the run wrote none' {
        $env:GITHUB_STEP_SUMMARY = Join-Path $script:Results '..' "step-$([guid]::NewGuid().ToString('N')).md"
        [void] (Write-Result 'run.log' 'secret-1')

        [void] (Invoke-Script @{ MASK_A = 'secret-1' } -Summary 'summary.md')

        $env:GITHUB_STEP_SUMMARY | Should -Not -Exist
    }
}

# The order that makes the masking hold: every secret of the step Run is a MASK_* of the step after it, nothing but that
# step writes the suite's results into the job summary, and nothing is uploaded without its success.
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

    It 'masks in a step of its own, also after a failed or cancelled run' {
        $script:Mask | Should -Not -BeNullOrEmpty
        $script:Mask | Should -Match '(?m)^        id: mask$'
        $script:Mask | Should -Match '(?m)^        if: always\(\)'
        $script:Mask | Should -Match '(?m)^        shell: pwsh$'
        $script:Mask | Should -Match 'Automation\.Shared/scripts/Protect-TestResults\.ps1 -Path \$env:RESULTS_DIR -Summary summary\.md'
        if ($script:Mask -match '-KeepHtmlReport') {
            $script:Mask | Should -Match "-KeepHtmlReport:\(\`$env:USE_MOCK_UI -eq 'true' -and \`$env:REPORT_TESTINY -ne 'true'\)" -Because 'only a run without a secret keeps it'
        }
    }

    It 'gives the masking every secret of the run' {
        $ofRun = @([regex]::Matches($script:Steps['Run'], 'secrets\.(\w+)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
        $ofMask = @([regex]::Matches($script:Mask, '(?m)^          MASK_\w+: .*secrets\.(\w+)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)

        $ofRun.Count | Should -BeGreaterThan 7
        $ofMask | Should -Be $ofRun
        foreach ($name in $script:Names | Where-Object { $_ -notin 'Run', 'Mask the secrets in the results' }) {
            $script:Steps[$name] | Should -Not -Match 'secrets\.' -Because "the step '$name' needs no secret"
        }
    }

    It 'uploads only what was masked' {
        $uploads = @($script:Names | Where-Object { $script:Steps[$_] -match 'uses: actions/upload-artifact@' })

        $uploads.Count | Should -Be 1
        $script:Steps[$uploads[0]] | Should -Match "(?m)^        if: \(failure\(\) \|\| cancelled\(\)\) && steps\.mask\.outcome == 'success'$"
        $script:Names.IndexOf('Mask the secrets in the results') | Should -Be ($script:Names.IndexOf('Run') + 1)
        $script:Names.IndexOf($uploads[0]) | Should -BeGreaterThan $script:Names.IndexOf('Mask the secrets in the results')
    }

    It "switches TUnit's HTML report off while the run has a secret" {
        $script:Yaml | Should -Match "(?m)^      TUNIT_DISABLE_HTML_REPORTER: ('true'|\`$\{\{ !inputs\.use_mock_ui \|\| inputs\.report_testiny \}\})$"
    }

    It "keeps the run's summary for the masking, and a machine's key out of the log" {
        $run = $script:Steps['Run']

        # The export comes before anything that writes into the summary.
        $export = $run.IndexOf('export GITHUB_STEP_SUMMARY="$results/summary.md"', [StringComparison]::Ordinal)
        $export | Should -BeGreaterThan 0
        $run.IndexOf('GITHUB_STEP_SUMMARY', [StringComparison]::Ordinal) | Should -Be ($export + 'export '.Length)
        $run.IndexOf('dotnet run', [StringComparison]::Ordinal) | Should -BeGreaterThan $export

        # Every run of the tests goes through the filter, and the exit code stays that of the tests.
        $run | Should -Match ([regex]::Escape("sed -uE 's/2s\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}/***/g'"))
        [regex]::Matches($run, '(?s)dotnet run .*?\n(?!\s+\|)').Count | Should -Be ([regex]::Matches($run, '(?s)dotnet run [^|]*?\| mask_keys\b').Count)
        $run | Should -Match ([regex]::Escape('"${arguments[@]}" 2>&1 | mask_keys | tee "$results/run.log"') + '\n\s+code=\$\{PIPESTATUS\[0\]\}')
    }

    It 'has the shape of a key as the script has it' {
        $source = [System.IO.File]::ReadAllText($script:ScriptPath)
        [regex]::Match($script:Steps['Run'], "sed -uE 's/([^/]+)/").Groups[1].Value | Should -Be ([regex]::Match($source, "keyPattern = \[regex\]::new\('([^']+)'").Groups[1].Value)
    }
}
