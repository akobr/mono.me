#Requires -Version 7.4
# Pester 5 tests of ApiDeployment.psm1 and Test-ApiDeployment.ps1 (424-395) against a fake HTTP endpoint: an
# HttpListener on http://localhost:<free port>/ in a thread job, answering from a synchronized table of routes (status,
# JSON body, headers, delay; a sequence of answers per route whose last one repeats) and recording every request.
#
#   Import-Module Pester -MinimumVersion 5.5.0
#   $configuration = New-PesterConfiguration
#   $configuration.Run.Path = 'src/Platform/Deployment/scripts/test'
#   $configuration.Output.Verbosity = 'Detailed'
#   Invoke-Pester -Configuration $configuration

BeforeAll {
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    Import-Module (Join-Path $PSScriptRoot '..' 'ApiDeployment.psm1') -Force
    $script:WrapperPath = Join-Path $PSScriptRoot '..' 'Test-ApiDeployment.ps1'

    $script:Commit = '63ed4d860cd2d5f7644c906d9430b6c285055498'
    $script:Previous = '4fb6fdad0' + ('1' * 31)
    $script:Other = 'b' * 40
    $script:ApiKeyText = '2s.sk_smoke.Q7x9Lm2Vn4Rt8Zp1'
    $script:SecretValue = 'smoke-secret-value-5c1e'
    $script:Release = '42.Platform.Storyteller.Api.Functions@0.10.63-alpha+63ed4d860c'
    $script:SmokeKey = '@42dotnet.deploy-check.default.rst.storyteller-api'
    $script:SmokePath = '/api/v1/42dotnet/deploy-check/default/configuration/rst.storyteller-api/resolved'
    $script:Repository = 'akobr/mono.me'
    $script:Token = 'ghs_fake_token_0123456789'

    function ConvertTo-TestSecureString([string] $Text) {
        $secure = [securestring]::new()
        foreach ($character in $Text.ToCharArray()) {
            $secure.AppendChar($character)
        }

        $secure.MakeReadOnly()
        $secure
    }

    $script:ApiKey = ConvertTo-TestSecureString $script:ApiKeyText

    # The fake endpoint. The listener is started here (so its port is known), served in a thread job, and stopped in
    # AfterAll. Requests are answered by one loop that never blocks on a delayed answer: those wait in a list until due.
    function Open-FakeApi {
        $state = [hashtable]::Synchronized(@{
                Routes   = [hashtable]::Synchronized(@{})
                Requests = [System.Collections.ArrayList]::Synchronized([System.Collections.ArrayList]::new())
                Errors   = [System.Collections.ArrayList]::Synchronized([System.Collections.ArrayList]::new())
                Stop     = $false
            })

        $listener = $null
        $port = 0
        for ($try = 1; $try -le 5 -and $null -eq $listener; $try++) {
            $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
            $probe.Start()
            $port = ([System.Net.IPEndPoint] $probe.LocalEndpoint).Port
            $probe.Stop()

            $candidate = [System.Net.HttpListener]::new()
            $candidate.Prefixes.Add("http://localhost:$port/")
            try {
                $candidate.Start()
                $listener = $candidate
            }
            catch {
                $candidate.Close()
            }
        }

        if ($null -eq $listener) {
            throw 'The fake API could not listen on a free port of localhost.'
        }

        $serve = {
            param($Listener, $State)

            function Send-Answer($Context, $Answer) {
                try {
                    $response = $Context.Response
                    $response.StatusCode = $Answer.Status
                    foreach ($header in $Answer.Headers.GetEnumerator()) {
                        $response.AddHeader([string] $header.Key, [string] $header.Value)
                    }

                    if ($Answer.ContentType) {
                        $response.ContentType = $Answer.ContentType
                    }

                    $bytes = [System.Text.Encoding]::UTF8.GetBytes([string] $Answer.Body)
                    $response.ContentLength64 = $bytes.Length
                    if ($Answer.StallBody) {
                        # the headers and one byte, then nothing until the client gives up
                        $response.OutputStream.Write($bytes, 0, 1)
                        $response.OutputStream.Flush()
                        return
                    }

                    if ($bytes.Length -gt 0) {
                        $response.OutputStream.Write($bytes, 0, $bytes.Length)
                    }

                    $response.Close()
                }
                catch {
                    # the client gave up (a timeout): nothing to answer
                    $null = $State.Errors.Add("$($_.Exception.Message)")
                    try { $Context.Response.Abort() } catch { $null = $_ }
                }
            }

            $pending = [System.Collections.Generic.List[object]]::new()
            $next = $Listener.GetContextAsync()
            while (-not $State.Stop) {
                try {
                    $received = $next.Wait(20)
                }
                catch {
                    break
                }

                if ($received) {
                    $context = $next.Result
                    $next = $Listener.GetContextAsync()

                    $request = $context.Request
                    $raw = $request.RawUrl
                    $path = ($raw -split '\?', 2)[0]
                    $headers = @{}
                    foreach ($name in $request.Headers.AllKeys) {
                        $headers[$name] = $request.Headers[$name]
                    }

                    $null = $State.Requests.Add(@{ Method = $request.HttpMethod; Url = $raw; Path = $path; Headers = $headers })

                    $route = $State.Routes["$($request.HttpMethod) $path"]
                    if ($null -eq $route) {
                        $answer = @{ Status = 404; Body = ''; ContentType = $null; Headers = @{}; DelayMs = 0; StallBody = $false }
                    }
                    else {
                        $answer = $route.Answers[[Math]::Min($route.Next, $route.Answers.Count - 1)]
                        $route.Next++
                    }

                    if ($answer.DelayMs -gt 0) {
                        $pending.Add(@{ Context = $context; Answer = $answer; Due = [DateTime]::UtcNow.AddMilliseconds($answer.DelayMs) })
                    }
                    else {
                        Send-Answer $context $answer
                    }
                }

                $now = [DateTime]::UtcNow
                foreach ($item in @($pending | Where-Object { $_.Due -le $now })) {
                    $null = $pending.Remove($item)
                    Send-Answer $item.Context $item.Answer
                }
            }
        }

        $job = Start-ThreadJob -ScriptBlock $serve -ArgumentList $listener, $state -Name "fake-api-$port"
        [pscustomobject]@{ Listener = $listener; State = $state; Job = $job; Url = "http://localhost:$port/" }
    }

    function Close-FakeApi($Fake) {
        if ($null -eq $Fake) {
            return
        }

        $Fake.State.Stop = $true
        try { $Fake.Listener.Stop() } catch { $null = $_ }
        try { $Fake.Listener.Close() } catch { $null = $_ }
        $null = $Fake.Job | Wait-Job -Timeout 5
        $Fake.Job | Remove-Job -Force
    }

    function Clear-FakeApi {
        $script:Fake.State.Routes.Clear()
        $script:Fake.State.Requests.Clear()
    }

    # A route answers with its answers in order, the last one again and again. An answer: Status (200), Json (an object
    # sent as JSON) or Body (text), Headers, DelayMs, StallBody (the headers and one byte of the body only).
    function Add-FakeRoute([string] $Path, [object[]] $Answers, [string] $Method = 'GET') {
        $prepared = foreach ($answer in $Answers) {
            $body = ''
            $contentType = $null
            if ($answer.Contains('Json')) {
                $body = ConvertTo-Json -InputObject $answer.Json -Depth 20 -Compress
                $contentType = 'application/json; charset=utf-8'
            }
            elseif ($answer.Contains('Body')) {
                $body = [string] $answer.Body
                $contentType = 'text/plain; charset=utf-8'
            }

            @{
                Status      = if ($answer.Contains('Status')) { [int] $answer.Status } else { 200 }
                Body        = $body
                ContentType = $contentType
                Headers     = if ($answer.Contains('Headers')) { $answer.Headers } else { @{} }
                DelayMs     = if ($answer.Contains('DelayMs')) { [int] $answer.DelayMs } else { 0 }
                StallBody   = $answer.Contains('StallBody')
            }
        }

        $script:Fake.State.Routes["$Method $Path"] = @{ Answers = @($prepared); Next = 0 }
    }

    function Get-FakeRequest([string] $Path) {
        @($script:Fake.State.Requests.ToArray() | Where-Object { -not $Path -or $_.Path -ceq $Path })
    }

    # The healthy API: AuthKit, the commit, and the smoke configuration with its secret resolved.
    function Add-HealthyApi {
        param(
            [string] $Commit = $script:Commit,
            [string] $SmokePath = $script:SmokePath,
            [hashtable] $Content = @{ secret = $script:SecretValue },
            [hashtable] $Bound = @{ secret = '@secret(deploy.check)' }
        )

        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Json = @{ Provider = 'AuthKit'; ClientId = 'client_01' } })
        Add-FakeRoute '/api/v1/health/build' @(@{ Json = @{ Commit = $Commit; BuiltAt = '2026-12-06T10:00:00+00:00'; Release = $script:Release } })
        Add-FakeRoute $SmokePath @(@{ Json = @{ AnnotationKey = 'rst.storyteller-api'; Version = 3; Content = $Content } })
        Add-FakeRoute ($SmokePath -replace '/resolved$', '') @(@{ Json = @{ AnnotationKey = 'rst.storyteller-api'; Version = 3; Content = $Bound } })
    }

    function Invoke-Check {
        param([hashtable] $Overrides = @{}, [string[]] $Remove = @())

        $parameters = @{
            BaseUrl               = "$($script:Fake.Url)api"
            ExpectedCommit        = $script:Commit
            SmokeKey              = $script:SmokeKey
            SmokeApiKey           = $script:ApiKey
            TimeoutSeconds        = 2
            SmokeTimeoutSeconds   = 2
            RetryIntervalSeconds  = 0.1
            RequestTimeoutSeconds = 1
        }

        foreach ($key in $Overrides.Keys) {
            $parameters[$key] = $Overrides[$key]
        }

        foreach ($key in $Remove) {
            $parameters.Remove($key)
        }

        Test-ApiDeployment @parameters
    }

    # A time from now as GitHub writes it (UTC, to the second).
    function Get-GitHubTime([timespan] $FromNow) {
        [datetimeoffset]::UtcNow.Add($FromNow).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [cultureinfo]::InvariantCulture)
    }

    # A GitHub artifact of the package and its run, as the REST API lists them. It expires in 20 days unless -ExpiresAt;
    # the run's head commit is the package's commit unless -HeadSha (a run by hand builds its ref from a later head).
    function ConvertTo-Artifact {
        param(
            [long] $Id,
            [long] $RunId,
            [string] $Commit = $script:Commit,
            [string] $CreatedAt = '2026-12-01T10:00:00Z',
            [bool] $Expired = $false,
            [string] $Branch = 'main',
            [long] $HeadRepositoryId = 1001,
            [AllowNull()] [object] $ExpiresAt = (Get-GitHubTime ([timespan]::FromDays(20))),
            [string] $HeadSha = $Commit
        )

        @{
            id           = $Id
            name         = "storyteller-api-functions-package-$Commit"
            expired      = $Expired
            created_at   = $CreatedAt
            expires_at   = $ExpiresAt
            workflow_run = @{ id = $RunId; head_branch = $Branch; head_sha = $HeadSha; repository_id = 1001; head_repository_id = $HeadRepositoryId }
        }
    }

    # GET compare/{base}...main of a run's head commit: the status (ahead: main is ahead of it) or another HTTP status.
    function Add-GitHubCompare {
        param([string] $HeadSha = $script:Commit, [string] $Status = 'ahead', [int] $HttpStatus = 200)

        $answer = if ($HttpStatus -eq 200) {
            @{ Json = @{ status = $Status; ahead_by = 3; behind_by = 0; total_commits = 3; commits = @() } }
        }
        else {
            @{ Status = $HttpStatus; Json = @{ message = 'Not Found' } }
        }

        Add-FakeRoute "/repos/$($script:Repository)/compare/$HeadSha...main" @($answer)
    }

    function Add-GitHubArtifact([string] $Commit, [object[]] $Artifacts) {
        Add-FakeRoute "/repos/$($script:Repository)/actions/artifacts" @(@{ Json = @{ total_count = $Artifacts.Count; artifacts = @($Artifacts) } })
    }

    function Add-GitHubRun {
        param(
            [long] $RunId,
            [string] $Path = '.github/workflows/Platform.Storyteller.Api.Functions.yml',
            [string] $RunEvent = 'push'
        )

        Add-FakeRoute "/repos/$($script:Repository)/actions/runs/$RunId" @(@{ Json = @{ id = $RunId; path = $Path; event = $RunEvent; head_branch = 'main' } })
    }

    $script:Fake = Open-FakeApi
}

AfterAll {
    Close-FakeApi $script:Fake
}

Describe 'Test-ApiDeployment' {
    BeforeEach {
        Clear-FakeApi
    }

    It 'passes when the API runs the commit, reports AuthKit and resolves the smoke secret' {
        Add-HealthyApi

        $result = Invoke-Check

        $result.Passed | Should -BeTrue
        $result.ExpectedCommit | Should -Be $script:Commit
        $result.RunningCommit | Should -Be $script:Commit
        $result.BuiltAt | Should -BeExactly '2026-12-06T10:00:00+00:00'
        $result.Release | Should -BeExactly $script:Release
        $result.StartedAt | Should -Not -BeNullOrEmpty
        $result.FinishedAt | Should -Not -BeNullOrEmpty
        @($result.Checks.Name) | Should -Be @('Availability', 'Build', 'Smoke read')
        @($result.Checks.Passed) | Should -Be @($true, $true, $true)
    }

    It 'sends no Authorization on the anonymous calls, and the API key on the smoke read' {
        Add-HealthyApi

        $null = Invoke-Check

        $anonymous = @(Get-FakeRequest '/api/v1/auth/configuration') + @(Get-FakeRequest '/api/v1/health/build')
        $anonymous.Count | Should -BeGreaterOrEqual 2
        foreach ($request in $anonymous) {
            $request.Headers.ContainsKey('Authorization') | Should -BeFalse
        }

        $smoke = @(Get-FakeRequest $script:SmokePath)
        $smoke.Count | Should -Be 1
        $smoke[0].Headers['Authorization'] | Should -BeExactly "ApiKey $($script:ApiKeyText)"
    }

    It 'never puts the API key or the secret value into the result' {
        Add-HealthyApi
        $passed = Invoke-Check
        Add-FakeRoute $script:SmokePath @(@{ Status = 401; Json = @{ Message = 'Unauthorized'; ErrorCode = 'InvalidApiKey' } })
        $failed = Invoke-Check

        foreach ($result in $passed, $failed) {
            $json = $result | ConvertTo-Json -Depth 10
            $json | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
            $json | Should -Not -Match ([regex]::Escape($script:SecretValue))
        }
    }

    It 'waits for a cold start: 503, then 200' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Status = 503 }, @{ Json = @{ Provider = 'AuthKit' } })

        $result = Invoke-Check

        $result.Passed | Should -BeTrue
        @(Get-FakeRequest '/api/v1/auth/configuration').Count | Should -Be 2
    }

    It 'waits while an instance of the old build still answers' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/health/build' @(@{ Json = @{ Commit = $script:Previous } }, @{ Json = @{ Commit = $script:Commit } })

        $result = Invoke-Check

        $result.Passed | Should -BeTrue
        $result.RunningCommit | Should -Be $script:Commit
        $result.BuiltAt | Should -BeNullOrEmpty
    }

    It 'fails on a wrong commit at the deadline and does not run the smoke read' {
        Add-HealthyApi -Commit $script:Other

        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 1 }

        $result.Passed | Should -BeFalse
        $result.RunningCommit | Should -Be $script:Other
        $result.Checks[0].Passed | Should -BeTrue
        $result.Checks[1].Passed | Should -BeFalse
        $result.Checks[1].Detail | Should -BeLike "Production runs $($script:Other), not $($script:Commit)*"
        $result.Checks[2].Passed | Should -BeNullOrEmpty
        $result.Checks[2].Detail | Should -BeLike 'Not run*build*'
        @(Get-FakeRequest $script:SmokePath).Count | Should -Be 0
    }

    It 'fails at once on 404 of the build: it predates the endpoint' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/health/build' @(@{ Status = 404 })

        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 30 }

        $result.Passed | Should -BeFalse
        $result.Checks[1].Detail | Should -BeLike '*404*predates*'
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 1
    }

    It 'fails on a 500 of the configuration until the deadline' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Status = 500; Json = @{ Message = 'boom'; ErrorCode = 'InternalError' } })

        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 1 }

        $result.Passed | Should -BeFalse
        $result.Checks[0].Passed | Should -BeFalse
        $result.Checks[0].Detail | Should -BeLike '*500 InternalServerError (ErrorCode InternalError)*'
        @(Get-FakeRequest '/api/v1/auth/configuration').Count | Should -BeGreaterThan 1
        $result.Checks[1].Passed | Should -BeNullOrEmpty
        $result.Checks[2].Passed | Should -BeNullOrEmpty
        $result.Checks[2].Detail | Should -BeLike 'Not run*availability*'
    }

    It 'fails on a <Status> of the configuration, a status without a name, without throwing' -TestCases @(
        @{ Status = 520; Expected = '*did not answer 200 within 1 s*the last answer: 520.'; Retried = $true }
        @{ Status = 499; Expected = 'v1/auth/configuration answered 499.'; Retried = $false }
    ) {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Status = $Status })

        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 1 }

        $result.Passed | Should -BeFalse
        $result.Checks[0].Name | Should -Be 'Availability'
        $result.Checks[0].Passed | Should -BeFalse
        $result.Checks[0].Detail | Should -BeLike $Expected
        $result.Checks[0].Detail | Should -Match "\b$Status\b"
        $requests = @(Get-FakeRequest '/api/v1/auth/configuration').Count
        if ($Retried) {
            $requests | Should -BeGreaterThan 1
        }
        else {
            $requests | Should -Be 1
        }
    }

    It 'names the ErrorCode of a status without a name' {
        Add-HealthyApi
        Add-FakeRoute $script:SmokePath @(@{ Status = 499; Json = @{ Message = 'Closed.'; ErrorCode = 'ClientClosedRequest' } })

        $result = Invoke-Check

        $result.Checks[2].Passed | Should -BeFalse
        $result.Checks[2].Detail | Should -BeLike '*answered 499 (ErrorCode ClientClosedRequest).'
    }

    It 'skips the build check with -SkipBuildCheck: a build without v1/health/build passes on availability and smoke read' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/health/build' @(@{ Status = 404 })

        $result = Invoke-Check -Overrides @{ SkipBuildCheck = $true } -Remove 'ExpectedCommit'

        $result.Passed | Should -BeTrue
        $result.ExpectedCommit | Should -BeNullOrEmpty
        $result.RunningCommit | Should -BeNullOrEmpty
        $result.BuiltAt | Should -BeNullOrEmpty
        $result.Release | Should -BeNullOrEmpty
        @($result.Checks.Name) | Should -Be @('Availability', 'Build', 'Smoke read')
        $result.Checks[0].Passed | Should -BeTrue
        $result.Checks[1].Passed | Should -BeNullOrEmpty
        $result.Checks[1].Detail | Should -BeExactly 'Skipped (-SkipBuildCheck): the commit of the running build is not checked.'
        $result.Checks[2].Passed | Should -BeTrue
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 0
        @(Get-FakeRequest $script:SmokePath).Count | Should -Be 1

        # without the switch the same build fails, as before
        $without = Invoke-Check
        $without.Passed | Should -BeFalse
        $without.Checks[1].Passed | Should -BeFalse
        $without.Checks[1].Detail | Should -BeLike '*404*predates*'
        $without.Checks[2].Passed | Should -BeNullOrEmpty
    }

    It 'keeps a given -ExpectedCommit with -SkipBuildCheck without asking for the build' {
        Add-HealthyApi -Commit $script:Other

        $result = Invoke-Check -Overrides @{ SkipBuildCheck = $true; ExpectedCommit = $script:Commit.ToUpperInvariant() }

        $result.Passed | Should -BeTrue
        $result.ExpectedCommit | Should -BeExactly $script:Commit
        $result.RunningCommit | Should -BeNullOrEmpty
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 0
    }

    It 'fails with -SkipBuildCheck when the <Case>' -TestCases @(
        @{ Case = 'smoke read fails'; Route = '/api/v1/42dotnet/deploy-check/default/configuration/rst.storyteller-api/resolved'; Answer = @{ Status = 403; Json = @{ ErrorCode = 'AccessDenied' } }; Failed = 2; NotRun = $null }
        @{ Case = 'availability fails'; Route = '/api/v1/auth/configuration'; Answer = @{ Json = @{ Provider = 'EntraId' } }; Failed = 0; NotRun = 2 }
    ) {
        Add-HealthyApi
        Add-FakeRoute $Route @($Answer)

        $result = Invoke-Check -Overrides @{ SkipBuildCheck = $true } -Remove 'ExpectedCommit'

        $result.Passed | Should -BeFalse
        $result.Checks[$Failed].Passed | Should -BeFalse
        $result.Checks[1].Passed | Should -BeNullOrEmpty
        $result.Checks[1].Detail | Should -BeLike 'Skipped (-SkipBuildCheck)*'
        if ($null -ne $NotRun) {
            $result.Checks[$NotRun].Passed | Should -BeNullOrEmpty
            $result.Checks[$NotRun].Detail | Should -BeLike 'Not run*availability*'
        }
    }

    It 'refuses a check without -ExpectedCommit and without -SkipBuildCheck, before any request' {
        Add-HealthyApi

        { Invoke-Check -Remove 'ExpectedCommit' } | Should -Throw '*No expected commit*-SkipBuildCheck*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'refuses an -ExpectedCommit that is not a full commit, also with -SkipBuildCheck' {
        { Invoke-Check -Overrides @{ ExpectedCommit = 'abc123'; SkipBuildCheck = $true } } | Should -Throw '*ExpectedCommit*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'fails on a timeout: the answer comes too late' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Json = @{ Provider = 'AuthKit' }; DelayMs = 3000 })

        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 2; RequestTimeoutSeconds = 1 }
        $clock.Stop()

        $result.Passed | Should -BeFalse
        $result.Checks[0].Passed | Should -BeFalse
        $result.Checks[0].Detail | Should -BeLike '*no answer*'
        $clock.Elapsed.TotalSeconds | Should -BeLessThan 6
    }

    It 'fails on a body that stalls after its headers' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Json = @{ Provider = 'AuthKit' }; StallBody = $true })

        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 2; RequestTimeoutSeconds = 1 }
        $clock.Stop()

        $result.Checks[0].Passed | Should -BeFalse
        $result.Checks[0].Detail | Should -BeLike '*no answer*'
        $clock.Elapsed.TotalSeconds | Should -BeLessThan 6
    }

    It 'fails the smoke read of a value that is not bound to a secret: <Case>' -TestCases @(
        @{ Case = 'a literal'; Value = 'smoke-secret-value-5c1e' }
        @{ Case = 'the default source, which takes public pairs'; Value = '@deploy.check' }
        @{ Case = 'a public pair'; Value = '@public(deploy.check)' }
        @{ Case = 'an interpolation'; Value = '@[x @secret(deploy.check)]' }
    ) {
        Add-HealthyApi -Bound @{ secret = $Value }

        $result = Invoke-Check

        $result.Passed | Should -BeFalse
        $result.Checks[2].Detail | Should -BeLike "*'secret' of the smoke configuration is not bound to a secret*"
        $result | ConvertTo-Json -Depth 10 | Should -Not -Match ([regex]::Escape($script:SecretValue))
    }

    It 'retries the read of the binding: 503, then 200' {
        Add-HealthyApi
        $path = $script:SmokePath -replace '/resolved$', ''
        Add-FakeRoute $path @(@{ Status = 503 }, @{ Json = @{ Content = @{ secret = '@secret(deploy.check)' } } })

        (Invoke-Check).Passed | Should -BeTrue
        @(Get-FakeRequest $path).Count | Should -Be 2
    }

    It 'fails when the binding can not be read' {
        Add-HealthyApi
        Add-FakeRoute ($script:SmokePath -replace '/resolved$', '') @(@{ Status = 403; Json = @{ ErrorCode = 'AccessDenied' } })

        (Invoke-Check).Checks[2].Detail | Should -BeLike '*with its bindings answered 403 Forbidden (ErrorCode AccessDenied)*'
    }

    It 'fails at once when the provider is another' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Json = @{ Provider = 'EntraId' } })

        $result = Invoke-Check -Overrides @{ TimeoutSeconds = 30 }

        $result.Passed | Should -BeFalse
        $result.Checks[0].Detail | Should -BeLike "*'EntraId', not 'AuthKit'*"
        @(Get-FakeRequest '/api/v1/auth/configuration').Count | Should -Be 1
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 0
    }

    It 'fails at once when the smoke read <Case>' -TestCases @(
        @{ Case = 'withholds the secret'; Answer = @{ Json = @{ Content = @{ secret = '@secret(deploy.check)' } }; Headers = @{ 'X-2S-Secrets-Withheld' = 'mtls-required' } }; Expected = '*withheld*mtls-required*--secrets-for any*' }
        @{ Case = 'withholds the secret for federated machines'; Answer = @{ Json = @{ Content = @{ secret = '@secret(deploy.check)' } }; Headers = @{ 'X-2S-Secrets-Withheld' = 'federation-required' } }; Expected = '*withheld*federation-required*--secrets-for any*' }
        @{ Case = 'keeps the expression'; Answer = @{ Json = @{ Content = @{ secret = '@secret(deploy.check)' } } }; Expected = "*'secret' was not resolved*" }
        @{ Case = 'has no property'; Answer = @{ Json = @{ Content = @{ other = 'value' } } }; Expected = "*no 'secret'*" }
        @{ Case = 'has an empty value'; Answer = @{ Json = @{ Content = @{ secret = '' } } }; Expected = '*not a non-empty string*' }
        @{ Case = 'is refused with 401'; Answer = @{ Status = 401; Json = @{ Message = 'The API key is not valid.'; ErrorCode = 'InvalidApiKey' } }; Expected = '*401 Unauthorized (ErrorCode InvalidApiKey)*' }
        @{ Case = 'is refused with 403'; Answer = @{ Status = 403; Json = @{ Message = 'No.'; ErrorCode = 'AccessDenied' } }; Expected = '*403 Forbidden (ErrorCode AccessDenied)*' }
        @{ Case = 'finds no configuration'; Answer = @{ Status = 404; Json = @{ Message = 'Not found.'; ErrorCode = 'NotFound' } }; Expected = '*404 NotFound (ErrorCode NotFound)*' }
    ) {
        Add-HealthyApi
        Add-FakeRoute $script:SmokePath @($Answer)

        $result = Invoke-Check -Overrides @{ SmokeTimeoutSeconds = 30 }

        $result.Passed | Should -BeFalse
        $result.Checks[0].Passed | Should -BeTrue
        $result.Checks[1].Passed | Should -BeTrue
        $result.Checks[2].Passed | Should -BeFalse
        $result.Checks[2].Detail | Should -BeLike $Expected
        @(Get-FakeRequest $script:SmokePath).Count | Should -Be 1
    }

    It 'passes the smoke read on 503, then 200' {
        Add-HealthyApi
        Add-FakeRoute $script:SmokePath @(
            @{ Status = 503; Json = @{ Message = 'The key is not available.'; ErrorCode = 'KeyEncryptionUnavailable' } }
            @{ Json = @{ Content = @{ secret = $script:SecretValue } } }
        )

        $result = Invoke-Check

        $result.Passed | Should -BeTrue
        @(Get-FakeRequest $script:SmokePath).Count | Should -Be 2
    }

    It 'fails the smoke read on 503 KeyEncryptionUnavailable after its timeout' {
        Add-HealthyApi
        Add-FakeRoute $script:SmokePath @(@{ Status = 503; Json = @{ Message = 'The key is not available.'; ErrorCode = 'KeyEncryptionUnavailable' } })

        $result = Invoke-Check -Overrides @{ SmokeTimeoutSeconds = 1 }

        $result.Passed | Should -BeFalse
        $result.Checks[2].Detail | Should -BeLike '*within 1 s*503 ServiceUnavailable (ErrorCode KeyEncryptionUnavailable)*'
        @(Get-FakeRequest $script:SmokePath).Count | Should -BeGreaterThan 1
    }

    It 'takes the smoke key <SmokeKey>, the base URL <Suffix> and the property <Property>' -TestCases @(
        @{ SmokeKey = '@42dotnet.deploy-check.default.rst.storyteller-api'; Suffix = 'api'; Property = 'secret'; Path = '/api/v1/42dotnet/deploy-check/default/configuration/rst.storyteller-api/resolved'; Content = @{ secret = 'v' } }
        @{ SmokeKey = '42dotnet.deploy-check.default.rst.storyteller-api'; Suffix = 'api/'; Property = ''; Path = '/api/v1/42dotnet/deploy-check/default/configuration/rst.storyteller-api/resolved'; Content = @{ secret = 'v' } }
        @{ SmokeKey = '@ops.check.main.unt.api.worker'; Suffix = 'api'; Property = 'deploy.secret'; Path = '/api/v1/ops/check/main/configuration/unt.api.worker/resolved'; Content = @{ deploy = @{ secret = 'v' } } }
        @{ SmokeKey = '@ops.a b.default.rst.storyteller-api'; Suffix = 'api'; Property = 'secret'; Path = '/api/v1/ops/a%20b/default/configuration/rst.storyteller-api/resolved'; Content = @{ secret = 'v' } }
    ) {
        $bound = if ($Property -eq 'deploy.secret') { @{ deploy = @{ secret = '@(deploy.check, secret)' } } } else { @{ secret = '@secret(deploy.check)' } }
        Add-HealthyApi -SmokePath $Path -Content $Content -Bound $bound

        $result = Invoke-Check -Overrides @{ BaseUrl = "$($script:Fake.Url)$Suffix"; SmokeKey = $SmokeKey; SmokeProperty = $Property }

        $result.Passed | Should -BeTrue
        @(Get-FakeRequest $Path).Count | Should -Be 1
    }

    It 'refuses a smoke key that is not a full key, before any request' {
        Add-HealthyApi

        foreach ($key in '@42dotnet.deploy-check.default', '@42dotnet.deploy-check.default.rst', '@42dotnet.deploy-check.rst.storyteller-api',
            '@42dotnet.deploy-check.default.rst.storyteller-api.more', '@42dotnet.deploy-check.default.xyz.api') {
            { Invoke-Check -Overrides @{ SmokeKey = $key } } | Should -Throw '*not a full key*' -Because $key
        }

        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'refuses an API key that is not an AccessKey, before any request: <Case>' -TestCases @(
        @{ Case = 'the id of the machine'; Key = '5f0c8a52-6f0e-4a53-9d1f-0d4f3b1c2a11' }
        @{ Case = 'without its secret'; Key = '2s.bWFjaGluZQ' }
        @{ Case = 'whitespace'; Key = '2s.bWFjaGluZQ.Q7x9 Lm2V' }
    ) {
        { Invoke-Check -Overrides @{ SmokeApiKey = (ConvertTo-TestSecureString $Key) } } | Should -Throw '*not an AccessKey*'
        @(Get-FakeRequest).Count | Should -Be 0
    }
}

Describe 'Get-ApiBuild' {
    BeforeEach {
        Clear-FakeApi
    }

    It 'returns the build on 200' {
        Add-FakeRoute '/api/v1/health/build' @(@{ Json = @{ Commit = $script:Commit.ToUpperInvariant(); BuiltAt = '2026-12-06T10:00:00Z'; Release = $script:Release } })

        $build = Get-ApiBuild -BaseUrl "$($script:Fake.Url)api/" -RetryIntervalSeconds 0

        $build.Commit | Should -BeExactly $script:Commit
        $build.BuiltAt | Should -BeExactly '2026-12-06T10:00:00Z'
        $build.Release | Should -BeExactly $script:Release
        @(Get-FakeRequest '/api/v1/health/build')[0].Headers.ContainsKey('Authorization') | Should -BeFalse
    }

    It 'retries a cold start: 503, then 200' {
        Add-FakeRoute '/api/v1/health/build' @(@{ Status = 503 }, @{ Json = @{ Commit = $script:Commit } })

        $build = Get-ApiBuild -BaseUrl "$($script:Fake.Url)api" -RetryIntervalSeconds 0

        $build.Commit | Should -Be $script:Commit
        $build.BuiltAt | Should -BeNullOrEmpty
        $build.Release | Should -BeNullOrEmpty
    }

    It 'returns $null on 404 at once' {
        Add-FakeRoute '/api/v1/health/build' @(@{ Status = 404 })

        Get-ApiBuild -BaseUrl "$($script:Fake.Url)api" -RetryIntervalSeconds 0 | Should -BeNullOrEmpty
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 1
    }

    It 'returns $null on a 520, a status without a name, without throwing' {
        Add-FakeRoute '/api/v1/health/build' @(@{ Status = 520 })

        $build = Get-ApiBuild -BaseUrl "$($script:Fake.Url)api" -Attempts 2 -RetryIntervalSeconds 0 -WarningVariable warnings -WarningAction SilentlyContinue

        $build | Should -BeNullOrEmpty
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 2
        "$warnings" | Should -BeLike '*the last answer: 520.'
    }

    It 'returns $null when no attempt is answered in time' {
        Add-FakeRoute '/api/v1/health/build' @(@{ Json = @{ Commit = $script:Commit }; DelayMs = 3000 })

        $build = Get-ApiBuild -BaseUrl "$($script:Fake.Url)api" -Attempts 2 -RequestTimeoutSeconds 1 -RetryIntervalSeconds 0 -WarningAction SilentlyContinue

        $build | Should -BeNullOrEmpty
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 2
    }

    It 'returns $null when nothing listens' {
        $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        $probe.Start()
        $port = ([System.Net.IPEndPoint] $probe.LocalEndpoint).Port
        $probe.Stop()

        Get-ApiBuild -BaseUrl "http://127.0.0.1:$port/api" -Attempts 1 -RequestTimeoutSeconds 2 -WarningAction SilentlyContinue | Should -BeNullOrEmpty
    }

    It 'returns $null on a 200 without a valid commit' {
        Add-FakeRoute '/api/v1/health/build' @(@{ Json = @{ Commit = 'not-a-commit' } })

        Get-ApiBuild -BaseUrl "$($script:Fake.Url)api" -RetryIntervalSeconds 0 -WarningAction SilentlyContinue | Should -BeNullOrEmpty
    }
}

Describe 'Find-ApiPackage' {
    BeforeEach {
        Clear-FakeApi
    }

    It 'finds the package of a push run of the workflow on main' {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 -ExpiresAt '2099-12-31T10:00:00Z')
        Add-GitHubRun -RunId 101
        Add-GitHubCompare

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url

        $package.Name | Should -BeExactly "storyteller-api-functions-package-$($script:Commit)"
        $package.ArtifactId | Should -Be 11
        $package.RunId | Should -Be 101
        $package.CreatedAt | Should -BeExactly '2026-12-01T10:00:00Z'
        $package.ExpiresAt | Should -BeExactly '2099-12-31T10:00:00Z'

        $list = @(Get-FakeRequest "/repos/$($script:Repository)/actions/artifacts")
        $list.Count | Should -Be 1
        $list[0].Url | Should -BeLike "*name=storyteller-api-functions-package-$($script:Commit)*"
        $list[0].Url | Should -BeLike '*per_page=100*'
        $compare = @(Get-FakeRequest "/repos/$($script:Repository)/compare/$($script:Commit)...main")
        $compare.Count | Should -Be 1
        $compare[0].Url | Should -BeLike '*per_page=1'
        foreach ($request in Get-FakeRequest) {
            $request.Headers['Authorization'] | Should -BeExactly "Bearer $($script:Token)"
            $request.Headers['Accept'] | Should -BeExactly 'application/vnd.github+json'
            $request.Headers['X-GitHub-Api-Version'] | Should -BeExactly '2022-11-28'
        }
    }

    It 'takes the newest of several, and compares their head commit with main once' {
        Add-GitHubArtifact $script:Commit @(
            ConvertTo-Artifact -Id 11 -RunId 101 -CreatedAt '2026-12-01T10:00:00Z'
            ConvertTo-Artifact -Id 13 -RunId 103 -CreatedAt '2026-12-03T10:00:00Z'
            ConvertTo-Artifact -Id 12 -RunId 102 -CreatedAt '2026-12-02T10:00:00Z'
        )
        Add-GitHubRun -RunId 101
        Add-GitHubRun -RunId 102 -RunEvent 'workflow_dispatch'
        Add-GitHubRun -RunId 103 -Path '.github/workflows/Platform.Storyteller.Api.Functions.yml@refs/heads/main' -RunEvent 'workflow_dispatch'
        Add-GitHubCompare

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url

        $package.RunId | Should -Be 103
        $package.ArtifactId | Should -Be 13
        @(Get-FakeRequest "/repos/$($script:Repository)/compare/$($script:Commit)...main").Count | Should -Be 1
    }

    It 'finds the package of a run by hand whose head is main, <Status> to it' -TestCases @(
        @{ Status = 'ahead' }
        @{ Status = 'identical' }
    ) {
        # a run by hand builds its ref (the package's commit) from the head of main at the time
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 -HeadSha $script:Other)
        Add-GitHubRun -RunId 101 -RunEvent 'workflow_dispatch'
        Add-GitHubCompare -HeadSha $script:Other -Status $Status

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url

        $package.RunId | Should -Be 101
        @(Get-FakeRequest "/repos/$($script:Repository)/compare/$($script:Other)...main").Count | Should -Be 1
    }

    It 'finds nothing when the only package is <Case>' -TestCases @(
        @{ Case = 'expired'; Artifact = @{ Expired = $true }; Run = @{} }
        @{ Case = 'past its expiry, not yet marked expired'; Artifact = @{ ExpiresAt = '2020-01-01T00:00:00Z' }; Run = @{} }
        @{ Case = 'of another branch'; Artifact = @{ Branch = 'feat/424-395' }; Run = @{} }
        @{ Case = 'of a fork'; Artifact = @{ HeadRepositoryId = 2002 }; Run = @{} }
        @{ Case = 'of another workflow'; Artifact = @{}; Run = @{ Path = '.github/workflows/Platform.Storyteller.Mcp.yml' } }
        @{ Case = 'of a pull request'; Artifact = @{}; Run = @{ RunEvent = 'pull_request' } }
        @{ Case = 'of a run without a head commit'; Artifact = @{ HeadSha = 'main' }; Run = @{} }
    ) {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 @Artifact)
        Add-GitHubRun -RunId 101 @Run
        Add-GitHubCompare

        Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url |
            Should -BeNullOrEmpty
    }

    It 'finds nothing when the run is on a tag named main whose commit is not on main: compare answers <Case>' -TestCases @(
        @{ Case = 'diverged'; Status = 'diverged'; HttpStatus = 200 }
        @{ Case = 'behind'; Status = 'behind'; HttpStatus = 200 }
        @{ Case = '404'; Status = ''; HttpStatus = 404 }
    ) {
        # a push of a tag named main: head_branch main, event push, the right workflow
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101)
        Add-GitHubRun -RunId 101
        Add-GitHubCompare -Status $Status -HttpStatus $HttpStatus

        Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url |
            Should -BeNullOrEmpty
        @(Get-FakeRequest "/repos/$($script:Repository)/compare/$($script:Commit)...main").Count | Should -Be 1
    }

    It 'takes the package of main over a newer one of a tag named main' {
        Add-GitHubArtifact $script:Commit @(
            ConvertTo-Artifact -Id 11 -RunId 101 -CreatedAt '2026-12-01T10:00:00Z'
            ConvertTo-Artifact -Id 12 -RunId 102 -CreatedAt '2026-12-02T10:00:00Z' -HeadSha $script:Other
        )
        Add-GitHubRun -RunId 101
        Add-GitHubRun -RunId 102
        Add-GitHubCompare
        Add-GitHubCompare -HeadSha $script:Other -Status 'diverged'

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url

        $package.RunId | Should -Be 101
    }

    It 'skips a package that expires within -MinimumLifetime, and finds it without' {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 -ExpiresAt (Get-GitHubTime ([timespan]::FromHours(1))))
        Add-GitHubRun -RunId 101
        Add-GitHubCompare

        Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url `
            -MinimumLifetime ([timespan]::FromDays(2)) | Should -BeNullOrEmpty
        @(Get-FakeRequest "/repos/$($script:Repository)/actions/runs/101").Count | Should -Be 0

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url
        $package.RunId | Should -Be 101
    }

    It 'finds a package that outlives -MinimumLifetime' {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 -ExpiresAt (Get-GitHubTime ([timespan]::FromDays(3))))
        Add-GitHubRun -RunId 101
        Add-GitHubCompare

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url `
            -MinimumLifetime ([timespan]::FromDays(2))

        $package.RunId | Should -Be 101
    }

    It 'skips a package whose expiry is <Case> only with a -MinimumLifetime' -TestCases @(
        @{ Case = 'not a date'; ExpiresAt = 'soon' }
        @{ Case = 'missing'; ExpiresAt = $null }
    ) {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 -ExpiresAt $ExpiresAt)
        Add-GitHubRun -RunId 101
        Add-GitHubCompare

        Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url `
            -MinimumLifetime ([timespan]::FromDays(2)) | Should -BeNullOrEmpty
        (Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url).RunId |
            Should -Be 101
    }

    It 'refuses a negative -MinimumLifetime' {
        { Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url `
                -MinimumLifetime ([timespan]::FromHours(-1)) } | Should -Throw '*must not be negative*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'finds nothing when no artifact has the name' {
        Add-GitHubArtifact $script:Commit @()

        Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url |
            Should -BeNullOrEmpty
    }

    It 'throws when GitHub refuses the token' {
        Add-FakeRoute "/repos/$($script:Repository)/actions/artifacts" @(@{ Status = 401; Json = @{ message = 'Bad credentials' } })

        { Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url } |
            Should -Throw '*GitHub answered 401*actions: read*'
    }

    It 'throws when GitHub refuses the comparison with main' {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101)
        Add-GitHubRun -RunId 101
        Add-FakeRoute "/repos/$($script:Repository)/compare/$($script:Commit)...main" @(@{ Status = 403; Json = @{ message = 'Resource not accessible by integration' } })

        { Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url } |
            Should -Throw '*GitHub answered 403 Forbidden*compare*contents: read*'
    }
}

Describe 'Test-ApiCommitSuperseded' {
    BeforeEach {
        Clear-FakeApi
    }

    It 'is <Expected> when the running commit is <Case>' -TestCases @(
        @{ Case = 'newer'; Status = 'ahead'; HttpStatus = 200; Expected = $true }
        @{ Case = 'older'; Status = 'behind'; HttpStatus = 200; Expected = $false }
        @{ Case = 'the same'; Status = 'identical'; HttpStatus = 200; Expected = $false }
        @{ Case = 'on another line'; Status = 'diverged'; HttpStatus = 200; Expected = $false }
        @{ Case = 'unknown to GitHub'; Status = ''; HttpStatus = 404; Expected = $false }
    ) {
        Add-FakeRoute "/repos/$($script:Repository)/compare/$($script:Commit)...$($script:Other)" @(@{ Status = $HttpStatus; Json = @{ status = $Status } })

        Test-ApiCommitSuperseded -Commit $script:Commit -RunningCommit $script:Other -Repository $script:Repository `
            -Token $script:Token -ApiUrl $script:Fake.Url | Should -Be $Expected
        @(Get-FakeRequest).Count | Should -Be 1
    }

    It 'throws when GitHub fails' {
        Add-FakeRoute "/repos/$($script:Repository)/compare/$($script:Commit)...$($script:Other)" @(@{ Status = 500 })

        { Test-ApiCommitSuperseded -Commit $script:Commit -RunningCommit $script:Other -Repository $script:Repository `
                -Token $script:Token -ApiUrl $script:Fake.Url } | Should -Throw '*GitHub answered 500*'
    }
}

# az and gh are fakes that throw: the script must stop at its own checks, or at the first call of az.
Describe 'Set-GitHubEnvironment.ps1' {
    BeforeAll {
        function az { throw 'az was called' }
        function gh { throw 'gh was called' }
        $script:EnvironmentPath = Join-Path $PSScriptRoot '..' 'Set-GitHubEnvironment.ps1'
    }

    It 'refuses an API key with whitespace before it calls az or gh' {
        $key = ConvertTo-TestSecureString 'sk_smoke Q7x9'

        { & $script:EnvironmentPath -DeploymentClientId 'id' -BaseAccountId 'user_01' -SmokeApiKey $key } |
            Should -Throw '*not an AccessKey*'
    }

    It 'refuses a smoke key that is not a full key, without repeating it' {
        $thrown = { & $script:EnvironmentPath -DeploymentClientId 'id' -BaseAccountId 'user_01' -SmokeKey $script:ApiKeyText } |
            Should -Throw '*not a full key*' -PassThru
        $thrown.Exception.Message | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
    }

    It 'goes on with no API key, an empty one and a well-formed one' {
        { & $script:EnvironmentPath -DeploymentClientId 'id' -BaseAccountId 'user_01' } | Should -Throw 'az was called'
        foreach ($key in [securestring]::new(), $script:ApiKey) {
            { & $script:EnvironmentPath -DeploymentClientId 'id' -BaseAccountId 'user_01' -SmokeApiKey $key } |
                Should -Throw 'az was called'
        }
    }
}

Describe 'Wait-ApiDeploymentEnd' {
    BeforeEach {
        Clear-FakeApi
        $script:WaitArguments = @{ StatusUrl = "$($script:Fake.Url)api/deployments/latest"; Token = $script:Token; TimeoutSeconds = 2; RetryIntervalSeconds = 0.1; RequestTimeoutSeconds = 1 }
    }

    It 'waits while the deployment runs, until it <Word>' -TestCases @(
        @{ Status = 4; Word = 'succeeded' }
        @{ Status = 3; Word = 'failed' }
        @{ Status = 6; Word = 'partly succeeded' }
        @{ Status = -1; Word = 'was cancelled' }
    ) {
        Add-FakeRoute '/api/deployments/latest' @(@{ Status = 202; Json = @{ status = 1 } }, @{ Json = @{ status = 2 } }, @{ Json = @{ status = $Status } })

        $result = Wait-ApiDeploymentEnd @script:WaitArguments

        $result.Ended | Should -BeTrue
        $result.Detail | Should -BeLike "The deployment $Word*"
        $requests = @(Get-FakeRequest '/api/deployments/latest')
        $requests.Count | Should -Be 3
        $requests[0].Headers['Authorization'] | Should -BeExactly "Bearer $($script:Token)"
    }

    It 'gives up at the deadline without throwing while the status is <Status>' -TestCases @(@{ Status = 0 }, @{ Status = 2 }, @{ Status = 5 }, @{ Status = 9999999999 }) {
        Add-FakeRoute '/api/deployments/latest' @(@{ Json = @{ status = $Status } })

        $result = Wait-ApiDeploymentEnd @script:WaitArguments

        $result.Ended | Should -BeFalse
        $result.Detail | Should -BeExactly 'The deployment is still running after 2 s.'
    }

    It 'gives up after three answers without a status: <Case>' -TestCases @(
        @{ Case = '403'; Answer = @{ Status = 403 } }
        @{ Case = '404'; Answer = @{ Status = 404 } }
        @{ Case = 'not JSON'; Answer = @{ Body = '<html>' } }
        @{ Case = 'a status that is no number'; Answer = @{ Json = @{ status = 'done' } } }
    ) {
        Add-FakeRoute '/api/deployments/latest' @($Answer)

        $result = Wait-ApiDeploymentEnd @script:WaitArguments -ErrorAction Stop

        $result.Ended | Should -BeFalse
        $result.Detail | Should -BeLike "*can't be read*"
        $result.Detail | Should -Not -Match ([regex]::Escape($script:Token))
        @(Get-FakeRequest '/api/deployments/latest').Count | Should -Be 3
    }

    It 'reads on after an answer without a status' {
        Add-FakeRoute '/api/deployments/latest' @(@{ Status = 503 }, @{ Status = 503 }, @{ Json = @{ status = 2 } }, @{ Status = 503 }, @{ Json = @{ status = 4 } })

        (Wait-ApiDeploymentEnd @script:WaitArguments).Ended | Should -BeTrue
    }
}

Describe 'Get-ApiRollbackPlan' {
    BeforeEach {
        Clear-FakeApi
    }

    It 'does nothing without a previous commit' {
        $plan = Get-ApiRollbackPlan -PreviousCommit '' -Commit $script:Commit -Repository $script:Repository -Token $script:Token -ApiUrl $script:Fake.Url

        $plan.Action | Should -Be 'None'
        $plan.Commit | Should -BeNullOrEmpty
        $plan.Reason | Should -BeLike '*No previous build is known; roll back by hand (runbook, Rolling back the API)*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'does nothing when the previous commit is the commit' {
        $plan = Get-ApiRollbackPlan -PreviousCommit $script:Commit.ToUpperInvariant() -Commit $script:Commit -Repository $script:Repository -Token $script:Token -ApiUrl $script:Fake.Url

        $plan.Action | Should -Be 'None'
        $plan.Commit | Should -Be $script:Commit
        $plan.Reason | Should -BeLike '*nothing to put back*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'redeploys the package of the previous commit' {
        Add-GitHubArtifact $script:Previous @(ConvertTo-Artifact -Id 21 -RunId 201 -Commit $script:Previous)
        Add-GitHubRun -RunId 201
        Add-GitHubCompare -HeadSha $script:Previous

        $plan = Get-ApiRollbackPlan -PreviousCommit $script:Previous -Commit $script:Commit -Repository $script:Repository -Token $script:Token -ApiUrl $script:Fake.Url

        $plan.Action | Should -Be 'Redeploy'
        $plan.Commit | Should -Be $script:Previous
        $plan.PackageRunId | Should -Be 201
        @(Get-FakeRequest "/repos/$($script:Repository)/actions/artifacts")[0].Url | Should -BeLike "*storyteller-api-functions-package-$($script:Previous)*"
    }

    It 'says how to build the previous commit again when its package is gone' {
        Add-GitHubArtifact $script:Previous @(ConvertTo-Artifact -Id 21 -RunId 201 -Commit $script:Previous -Expired $true)

        $plan = Get-ApiRollbackPlan -PreviousCommit $script:Previous -Commit $script:Commit -Repository $script:Repository -Token $script:Token -ApiUrl $script:Fake.Url

        $plan.Action | Should -Be 'Unavailable'
        $plan.Commit | Should -Be $script:Previous
        $plan.PackageRunId | Should -BeNullOrEmpty
        $plan.Reason | Should -BeLike "*gh workflow run Platform.Storyteller.Api.Functions.yml --ref main -f ref=$($script:Previous)*"
    }

    It 'says how to build the previous commit again when the lookup fails' {
        Add-FakeRoute "/repos/$($script:Repository)/actions/artifacts" @(@{ Status = 502 })

        $plan = Get-ApiRollbackPlan -PreviousCommit $script:Previous -Commit $script:Commit -Repository $script:Repository -Token $script:Token -ApiUrl $script:Fake.Url

        $plan.Action | Should -Be 'Unavailable'
        $plan.Reason | Should -BeLike "*502*gh workflow run Platform.Storyteller.Api.Functions.yml --ref main -f ref=$($script:Previous)*"
    }
}

Describe 'Format-ApiDeploymentSummary' {
    BeforeAll {
        $script:Passed = [pscustomobject]@{
            Passed = $true; ExpectedCommit = $script:Commit; RunningCommit = $script:Commit; BuiltAt = '2026-12-06T10:00:00Z'
            Release = $script:Release; StartedAt = '2026-12-06T10:05:00.0000000+00:00'; FinishedAt = '2026-12-06T10:06:00.0000000+00:00'
            Checks = @(
                [pscustomobject]@{ Name = 'Availability'; Passed = $true; Detail = 'v1/auth/configuration answered 200.' }
                [pscustomobject]@{ Name = 'Build'; Passed = $true; Detail = "Production runs $($script:Commit)." }
                [pscustomobject]@{ Name = 'Smoke read'; Passed = $true; Detail = 'The secret resolved.' }
            )
        }

        $script:Failed = [pscustomobject]@{
            Passed = $false; ExpectedCommit = $script:Commit; RunningCommit = $script:Other; BuiltAt = $null
            Release = $null; StartedAt = '2026-12-06T10:05:00.0000000+00:00'; FinishedAt = '2026-12-06T10:10:00.0000000+00:00'
            Checks = @(
                [pscustomobject]@{ Name = 'Availability'; Passed = $true; Detail = 'ok' }
                [pscustomobject]@{ Name = 'Build'; Passed = $false; Detail = "Production runs $($script:Other), not $($script:Commit) | after 300 s." }
                [pscustomobject]@{ Name = 'Smoke read'; Passed = $null; Detail = 'Not run: the build check failed.' }
            )
        }
    }

    It 'shows the commits, the package and every check' {
        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -PreviousCommit $script:Previous -Repository $script:Repository `
            -PackageRunId '123' -CheckResult $script:Passed

        $markdown | Should -Match ([regex]::Escape('**Passed**: production runs'))
        $markdown | Should -Match ([regex]::Escape("[``63ed4d860c``](https://github.com/akobr/mono.me/commit/$($script:Commit))"))
        $markdown | Should -Match ([regex]::Escape("(https://github.com/akobr/mono.me/commit/$($script:Previous))"))
        $markdown | Should -Match ([regex]::Escape('[run 123](https://github.com/akobr/mono.me/actions/runs/123)'))
        $markdown | Should -Match ([regex]::Escape('| Availability | Passed | v1/auth/configuration answered 200. |'))
        $markdown | Should -Match ([regex]::Escape('| Smoke read | Passed | The secret resolved. |'))
        $markdown | Should -Match ([regex]::Escape('2026-12-06 10:05:00 UTC to 2026-12-06 10:06:00 UTC'))
        $markdown | Should -Not -Match '### The rollback'
    }

    It 'links the Sentry release with an organization' {
        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -Repository $script:Repository -CheckResult $script:Passed -SentryOrganization '42fornet'

        $escaped = [uri]::EscapeDataString($script:Release)
        $escaped | Should -Match '%40'
        $escaped | Should -Match '%2B'
        $markdown | Should -Match ([regex]::Escape("[``$($script:Release)``](https://42fornet.sentry.io/releases/$escaped/)"))
    }

    It 'names the release without an organization' {
        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -Repository $script:Repository -CheckResult $script:Passed

        $markdown | Should -Match ([regex]::Escape("| Sentry release | ``$($script:Release)`` |"))
        $markdown | Should -Not -Match 'sentry\.io'
    }

    It 'says that no release was reported' {
        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -Repository $script:Repository -CheckResult $script:Failed -SentryOrganization '42fornet'

        $markdown | Should -Match 'Sentry release \| not reported'
        $markdown | Should -Not -Match 'sentry\.io'
    }

    It 'shows a failed check, the rollback and the check of the rollback' {
        $plan = [pscustomobject]@{ Action = 'Redeploy'; Commit = $script:Previous; PackageRunId = 201; Reason = "The package of $($script:Previous) from run 201 is deployed again." }
        $rollbackCheck = [pscustomobject]@{
            Passed = $true; ExpectedCommit = $script:Previous; RunningCommit = $script:Previous; BuiltAt = $null; Release = $null
            StartedAt = '2026-12-06T10:12:00Z'; FinishedAt = '2026-12-06T10:13:00Z'
            Checks = @([pscustomobject]@{ Name = 'Availability'; Passed = $true; Detail = 'ok' })
        }

        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -PreviousCommit $script:Previous -Repository $script:Repository `
            -PackageRunId '123' -CheckResult $script:Failed -RollbackPlan $plan -RollbackCheckResult $rollbackCheck

        $markdown | Should -Match ([regex]::Escape('**Failed**: the check of'))
        $markdown | Should -Match ([regex]::Escape('| Build | **Failed** | Production runs'))
        $markdown | Should -Match ([regex]::Escape('\| after 300 s. |'))
        $markdown | Should -Match ([regex]::Escape('| Smoke read | Not run | Not run: the build check failed. |'))
        $markdown | Should -Match ([regex]::Escape('Decision: **Redeploy**.'))
        $markdown | Should -Match ([regex]::Escape('**The previous build [`4fb6fdad01`]'))
        $markdown | Should -Match 'serves again'
        $markdown | Should -Match '#### The check of the rollback'
    }

    It 'reads a check result written as JSON' {
        $fromJson = $script:Failed | ConvertTo-Json -Depth 5 | ConvertFrom-Json
        $plan = [pscustomobject]@{ Action = 'Unavailable'; Commit = $script:Previous; PackageRunId = $null; Reason = 'gh workflow run Platform.Storyteller.Api.Functions.yml --ref main -f ref=x' }

        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -Repository $script:Repository -CheckResult $fromJson -RollbackPlan $plan

        $markdown | Should -Match ([regex]::Escape('| Smoke read | Not run |'))
        $markdown | Should -Match ([regex]::Escape('2026-12-06 10:05:00 UTC to 2026-12-06 10:10:00 UTC'))
        $markdown | Should -Match ([regex]::Escape('Decision: **Unavailable**.'))
        $markdown | Should -Match 'Previous commit \| unknown'
    }

    It 'says when nothing was deployed' {
        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -PreviousCommit $script:Previous -Repository $script:Repository -NotDeployed

        $markdown | Should -Match 'Not deployed.*production was not changed'
        $markdown | Should -Not -Match 'failed before its check'
    }

    It 'says when the deployment failed before its check' {
        $plan = [pscustomobject]@{ Action = 'Redeploy'; Commit = $script:Previous; PackageRunId = 201; Reason = 'r' }

        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -PreviousCommit $script:Previous -Repository $script:Repository -RollbackPlan $plan

        $markdown | Should -Match 'failed before its check'
        $markdown | Should -Match 'did not reach its check'
    }
}

Describe 'Test-ApiDeployment.ps1' {
    BeforeEach {
        Clear-FakeApi
        $script:SavedKey = $env:STORYTELLER_SMOKE_API_KEY
        $script:SavedSmokeKey = $env:STORYTELLER_SMOKE_KEY
        $script:SavedSmokeProperty = $env:STORYTELLER_SMOKE_PROPERTY
        $env:STORYTELLER_SMOKE_PROPERTY = $null
        $env:STORYTELLER_SMOKE_API_KEY = $script:ApiKeyText
        $env:STORYTELLER_SMOKE_KEY = $script:SmokeKey
        $script:ResultFile = Join-Path ([System.IO.Path]::GetTempPath()) "api-check-$([guid]::NewGuid()).json"
    }

    AfterEach {
        $env:STORYTELLER_SMOKE_API_KEY = $script:SavedKey
        $env:STORYTELLER_SMOKE_KEY = $script:SavedSmokeKey
        $env:STORYTELLER_SMOKE_PROPERTY = $script:SavedSmokeProperty
        Remove-Item -Path $script:ResultFile -Force -ErrorAction SilentlyContinue
    }

    It 'passes with the key from STORYTELLER_SMOKE_API_KEY and writes the result without it' {
        Add-HealthyApi

        & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -ExpectedCommit $script:Commit -RetryIntervalSeconds 0.1 `
            -TimeoutSeconds 2 -SmokeTimeoutSeconds 2 -RequestTimeoutSeconds 1 -ResultPath $script:ResultFile 6>$null

        $text = Get-Content -Path $script:ResultFile -Raw
        $text | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
        $text | Should -Not -Match ([regex]::Escape($script:SecretValue))
        ($text | ConvertFrom-Json).Passed | Should -BeTrue
        @(Get-FakeRequest $script:SmokePath)[0].Headers['Authorization'] | Should -BeExactly "ApiKey $($script:ApiKeyText)"
    }

    It 'throws when the check fails, after writing the result' {
        Add-HealthyApi -Commit $script:Other

        { & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -ExpectedCommit $script:Commit -RetryIntervalSeconds 0.1 `
                -TimeoutSeconds 1 -RequestTimeoutSeconds 1 -ResultPath $script:ResultFile 6>$null } |
            Should -Throw "*Build: Production runs $($script:Other), not $($script:Commit)*"

        (Get-Content -Path $script:ResultFile -Raw | ConvertFrom-Json).Passed | Should -BeFalse
    }

    It 'takes the key as a SecureString' {
        Add-HealthyApi
        $env:STORYTELLER_SMOKE_API_KEY = $null

        & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -ExpectedCommit $script:Commit -SmokeApiKey $script:ApiKey `
            -RetryIntervalSeconds 0.1 -TimeoutSeconds 2 -SmokeTimeoutSeconds 2 -RequestTimeoutSeconds 1 6>$null

        @(Get-FakeRequest $script:SmokePath)[0].Headers['Authorization'] | Should -BeExactly "ApiKey $($script:ApiKeyText)"
    }

    It 'throws without an API key' {
        $env:STORYTELLER_SMOKE_API_KEY = $null

        { & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -ExpectedCommit $script:Commit 6>$null } |
            Should -Throw '*No API key of the smoke machine*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'writes a failed result and throws when the check can not run: <Case>' -TestCases @(
        @{ Case = 'a smoke key that is not a full key'; Changes = @{ SmokeKey = 'not-a-full-key' }; ApiKey = '2s.sk_smoke.Q7x9Lm2Vn4Rt8Zp1'; Expected = '*not a full key*' }
        @{ Case = 'an API key with whitespace'; Changes = @{}; ApiKey = '2s.sk_smoke Q7x9Lm2Vn4Rt8Zp1'; Expected = '*not an AccessKey*' }
        @{ Case = 'no smoke key'; Changes = @{ SmokeKey = '' }; ApiKey = '2s.sk_smoke.Q7x9Lm2Vn4Rt8Zp1'; Expected = '*No smoke key*' }
        @{ Case = 'no expected commit'; Changes = @{ ExpectedCommit = $null }; ApiKey = '2s.sk_smoke.Q7x9Lm2Vn4Rt8Zp1'; Expected = '*No expected commit*-SkipBuildCheck*' }
    ) {
        Add-HealthyApi
        $env:STORYTELLER_SMOKE_API_KEY = $ApiKey
        if ($Case -eq 'no smoke key') {
            $env:STORYTELLER_SMOKE_KEY = $null
        }

        # a $null change leaves the argument out
        $wrapperArguments = @{
            BaseUrl               = "$($script:Fake.Url)api"
            ExpectedCommit        = $script:Commit
            RetryIntervalSeconds  = 0.1
            TimeoutSeconds        = 2
            SmokeTimeoutSeconds   = 2
            RequestTimeoutSeconds = 1
            ResultPath            = $script:ResultFile
        }
        foreach ($key in $Changes.Keys) {
            if ($null -eq $Changes[$key]) {
                $wrapperArguments.Remove($key)
            }
            else {
                $wrapperArguments[$key] = $Changes[$key]
            }
        }

        $thrown = $null
        try {
            & $script:WrapperPath @wrapperArguments 6>$null
        }
        catch {
            $thrown = $_
        }

        $thrown | Should -Not -BeNullOrEmpty
        $thrown.Exception.Message | Should -BeLike $Expected
        $thrown.Exception.Message | Should -Not -Match ([regex]::Escape($ApiKey))
        @(Get-FakeRequest).Count | Should -Be 0

        Test-Path -Path $script:ResultFile | Should -BeTrue
        $text = Get-Content -Path $script:ResultFile -Raw
        $text | Should -Not -Match ([regex]::Escape($ApiKey))
        $text | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
        $written = $text | ConvertFrom-Json
        $written.Passed | Should -BeFalse
        if ($wrapperArguments.ContainsKey('ExpectedCommit')) {
            $written.ExpectedCommit | Should -Be $script:Commit
        }
        else {
            $written.ExpectedCommit | Should -BeNullOrEmpty
        }

        $written.RunningCommit | Should -BeNullOrEmpty
        $written.BuiltAt | Should -BeNullOrEmpty
        $written.Release | Should -BeNullOrEmpty
        $written.StartedAt | Should -Not -BeNullOrEmpty
        $written.FinishedAt | Should -Not -BeNullOrEmpty
        @($written.Checks).Count | Should -Be 1
        $written.Checks[0].Name | Should -BeExactly 'Check'
        $written.Checks[0].Passed | Should -BeFalse
        $written.Checks[0].Detail | Should -BeLike "The check could not run: $Expected"

        # the summary reads it like any other result
        $markdown = Format-ApiDeploymentSummary -Commit $script:Commit -Repository $script:Repository -CheckResult $written
        $markdown | Should -Match ([regex]::Escape('| Check | **Failed** | The check could not run: '))
    }

    It 'masks the API key in the failed result and the error when a message holds it' {
        # the API key inside a smoke key: the start message names the smoke key, the module's error doesn't
        Add-HealthyApi

        $thrown = $null
        $printed = [System.Collections.Generic.List[string]]::new()
        try {
            & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -ExpectedCommit $script:Commit `
                -SmokeKey "ops.$($script:ApiKeyText)" -ResultPath $script:ResultFile 6>&1 | ForEach-Object { $printed.Add("$_") }
        }
        catch {
            $thrown = $_
        }

        $output = $printed -join "`n"
        $output | Should -Match ([regex]::Escape('smoke key ops.***,'))
        $output | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
        $thrown.Exception.Message | Should -BeLike '*The smoke key is not a full key*'
        $thrown.Exception.Message | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
        $text = Get-Content -Path $script:ResultFile -Raw
        $text | Should -Not -Match ([regex]::Escape($script:ApiKeyText))
        ($text | ConvertFrom-Json).Checks[0].Detail | Should -BeLike 'The check could not run: The smoke key is not a full key*'
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'calls nothing with -ValidateOnly and well-formed settings' {
        & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -ValidateOnly 6>$null

        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'refuses <Case> with -ValidateOnly, without a call' -TestCases @(
        @{ Case = 'a smoke key that is not a full key'; Key = '42dotnet.deploy-check'; ApiKey = '2s.bWFjaGluZQ.Q7x9'; Expected = '*not a full key*' }
        @{ Case = 'an API key with whitespace'; Key = '@42dotnet.deploy-check.default.rst.storyteller-api'; ApiKey = '2s.bWFjaGluZQ.Q7 x9'; Expected = '*not an AccessKey*' }
    ) {
        $env:STORYTELLER_SMOKE_API_KEY = $ApiKey

        { & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -SmokeKey $Key -ValidateOnly 6>$null } | Should -Throw $Expected
        @(Get-FakeRequest).Count | Should -Be 0
    }

    It 'passes with -SkipBuildCheck on a build without v1/health/build' {
        Add-HealthyApi
        Add-FakeRoute '/api/v1/health/build' @(@{ Status = 404 })

        & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -SkipBuildCheck -RetryIntervalSeconds 0.1 `
            -TimeoutSeconds 2 -SmokeTimeoutSeconds 2 -RequestTimeoutSeconds 1 -ResultPath $script:ResultFile 6>$null

        $written = Get-Content -Path $script:ResultFile -Raw | ConvertFrom-Json
        $written.Passed | Should -BeTrue
        $written.ExpectedCommit | Should -BeNullOrEmpty
        $written.Checks[1].Name | Should -BeExactly 'Build'
        $written.Checks[1].Passed | Should -BeNullOrEmpty
        $written.Checks[1].Detail | Should -BeExactly 'Skipped (-SkipBuildCheck): the commit of the running build is not checked.'
        @(Get-FakeRequest '/api/v1/health/build').Count | Should -Be 0
        @(Get-FakeRequest $script:SmokePath).Count | Should -Be 1
    }

    It 'throws with -SkipBuildCheck when the smoke read fails, naming the base URL' {
        Add-HealthyApi
        Add-FakeRoute $script:SmokePath @(@{ Status = 401; Json = @{ ErrorCode = 'InvalidApiKey' } })

        { & $script:WrapperPath -BaseUrl "$($script:Fake.Url)api" -SkipBuildCheck -RetryIntervalSeconds 0.1 `
                -TimeoutSeconds 2 -SmokeTimeoutSeconds 2 -RequestTimeoutSeconds 1 -ResultPath $script:ResultFile 6>$null } |
            Should -Throw "*The check of $($script:Fake.Url)api failed: Smoke read: *401 Unauthorized*"

        (Get-Content -Path $script:ResultFile -Raw | ConvertFrom-Json).Passed | Should -BeFalse
    }
}
