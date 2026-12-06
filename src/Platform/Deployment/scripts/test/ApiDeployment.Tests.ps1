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
    $script:ApiKeyText = 'sk_smoke_Q7x9Lm2Vn4Rt8Zp1'
    $script:SecretValue = 'smoke-secret-value-5c1e'
    $script:Release = '42.Platform.Storyteller.Api.Functions@0.10.63-alpha+63ed4d860c'
    $script:SmokeKey = '@ops.deploy-check.default.rst.api'
    $script:SmokePath = '/api/v1/ops/deploy-check/default/configuration/rst.api/resolved'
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
                        $answer = @{ Status = 404; Body = ''; ContentType = $null; Headers = @{}; DelayMs = 0 }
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
    # sent as JSON) or Body (text), Headers, DelayMs.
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
            [hashtable] $Content = @{ secret = $script:SecretValue }
        )

        Add-FakeRoute '/api/v1/auth/configuration' @(@{ Json = @{ Provider = 'AuthKit'; ClientId = 'client_01' } })
        Add-FakeRoute '/api/v1/health/build' @(@{ Json = @{ Commit = $Commit; BuiltAt = '2026-12-06T10:00:00+00:00'; Release = $script:Release } })
        Add-FakeRoute $SmokePath @(@{ Json = @{ AnnotationKey = 'rst.api'; Version = 3; Content = $Content } })
    }

    function Invoke-Check {
        param([hashtable] $Overrides = @{})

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

        Test-ApiDeployment @parameters
    }

    # A GitHub artifact of the package and its run, as the REST API lists them.
    function ConvertTo-Artifact {
        param(
            [long] $Id,
            [long] $RunId,
            [string] $Commit = $script:Commit,
            [string] $CreatedAt = '2026-12-01T10:00:00Z',
            [bool] $Expired = $false,
            [string] $Branch = 'main',
            [long] $HeadRepositoryId = 1001
        )

        @{
            id           = $Id
            name         = "storyteller-api-functions-package-$Commit"
            expired      = $Expired
            created_at   = $CreatedAt
            expires_at   = '2026-12-31T10:00:00Z'
            workflow_run = @{ id = $RunId; head_branch = $Branch; head_sha = $Commit; repository_id = 1001; head_repository_id = $HeadRepositoryId }
        }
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
        @{ Case = 'withholds the secret'; Answer = @{ Json = @{ Content = @{ secret = '@secret(deploy.check)' } }; Headers = @{ 'X-2S-Secrets-Withheld' = 'mtls-required' } }; Expected = '*withheld*mtls-required*' }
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
        @{ SmokeKey = '@ops.deploy-check.default.rst.api'; Suffix = 'api'; Property = 'secret'; Path = '/api/v1/ops/deploy-check/default/configuration/rst.api/resolved'; Content = @{ secret = 'v' } }
        @{ SmokeKey = 'ops.deploy-check.default.rst.api'; Suffix = 'api/'; Property = ''; Path = '/api/v1/ops/deploy-check/default/configuration/rst.api/resolved'; Content = @{ secret = 'v' } }
        @{ SmokeKey = '@ops.check.main.unt.api.worker'; Suffix = 'api'; Property = 'deploy.secret'; Path = '/api/v1/ops/check/main/configuration/unt.api.worker/resolved'; Content = @{ deploy = @{ secret = 'v' } } }
        @{ SmokeKey = '@ops.a b.default.rst.api'; Suffix = 'api'; Property = 'secret'; Path = '/api/v1/ops/a%20b/default/configuration/rst.api/resolved'; Content = @{ secret = 'v' } }
    ) {
        Add-HealthyApi -SmokePath $Path -Content $Content

        $result = Invoke-Check -Overrides @{ BaseUrl = "$($script:Fake.Url)$Suffix"; SmokeKey = $SmokeKey; SmokeProperty = $Property }

        $result.Passed | Should -BeTrue
        @(Get-FakeRequest $Path).Count | Should -Be 1
    }

    It 'refuses a smoke key that is not a full key, before any request' {
        Add-HealthyApi

        { Invoke-Check -Overrides @{ SmokeKey = '@ops.deploy-check.default' } } | Should -Throw '*not a full key*'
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
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101)
        Add-GitHubRun -RunId 101

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url

        $package.Name | Should -BeExactly "storyteller-api-functions-package-$($script:Commit)"
        $package.ArtifactId | Should -Be 11
        $package.RunId | Should -Be 101
        $package.CreatedAt | Should -BeExactly '2026-12-01T10:00:00Z'
        $package.ExpiresAt | Should -BeExactly '2026-12-31T10:00:00Z'

        $list = @(Get-FakeRequest "/repos/$($script:Repository)/actions/artifacts")
        $list.Count | Should -Be 1
        $list[0].Url | Should -BeLike "*name=storyteller-api-functions-package-$($script:Commit)*"
        $list[0].Url | Should -BeLike '*per_page=100*'
        foreach ($request in Get-FakeRequest) {
            $request.Headers['Authorization'] | Should -BeExactly "Bearer $($script:Token)"
            $request.Headers['Accept'] | Should -BeExactly 'application/vnd.github+json'
            $request.Headers['X-GitHub-Api-Version'] | Should -BeExactly '2022-11-28'
        }
    }

    It 'takes the newest of several' {
        Add-GitHubArtifact $script:Commit @(
            ConvertTo-Artifact -Id 11 -RunId 101 -CreatedAt '2026-12-01T10:00:00Z'
            ConvertTo-Artifact -Id 13 -RunId 103 -CreatedAt '2026-12-03T10:00:00Z'
            ConvertTo-Artifact -Id 12 -RunId 102 -CreatedAt '2026-12-02T10:00:00Z'
        )
        Add-GitHubRun -RunId 101
        Add-GitHubRun -RunId 102 -RunEvent 'workflow_dispatch'
        Add-GitHubRun -RunId 103 -Path '.github/workflows/Platform.Storyteller.Api.Functions.yml@refs/heads/main' -RunEvent 'workflow_dispatch'

        $package = Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url

        $package.RunId | Should -Be 103
        $package.ArtifactId | Should -Be 13
    }

    It 'finds nothing when the only package is <Case>' -TestCases @(
        @{ Case = 'expired'; Artifact = @{ Expired = $true }; Run = @{} }
        @{ Case = 'of another branch'; Artifact = @{ Branch = 'feat/424-395' }; Run = @{} }
        @{ Case = 'of a fork'; Artifact = @{ HeadRepositoryId = 2002 }; Run = @{} }
        @{ Case = 'of another workflow'; Artifact = @{}; Run = @{ Path = '.github/workflows/Platform.Storyteller.Mcp.yml' } }
        @{ Case = 'of a pull request'; Artifact = @{}; Run = @{ RunEvent = 'pull_request' } }
    ) {
        Add-GitHubArtifact $script:Commit @(ConvertTo-Artifact -Id 11 -RunId 101 @Artifact)
        Add-GitHubRun -RunId 101 @Run

        Find-ApiPackage -Repository $script:Repository -Commit $script:Commit -Token $script:Token -ApiUrl $script:Fake.Url |
            Should -BeNullOrEmpty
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
        $env:STORYTELLER_SMOKE_API_KEY = $script:ApiKeyText
        $env:STORYTELLER_SMOKE_KEY = $script:SmokeKey
        $script:ResultFile = Join-Path ([System.IO.Path]::GetTempPath()) "api-check-$([guid]::NewGuid()).json"
    }

    AfterEach {
        $env:STORYTELLER_SMOKE_API_KEY = $script:SavedKey
        $env:STORYTELLER_SMOKE_KEY = $script:SavedSmokeKey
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
}
