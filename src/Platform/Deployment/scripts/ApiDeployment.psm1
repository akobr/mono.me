#Requires -Version 7.4
# The deployment of the Storyteller API from GitHub (424-395, docs/Platform/Deployment/specs/2026-12-06 Deploy the
# Storyteller API from GitHub.md): the check of a deployment, the lookup of a commit's package among the artifacts of the
# workflow Platform.Storyteller.Api.Functions.yml, the rollback decision and the job summary. The workflow's pwsh steps
# import it, Test-ApiDeployment.ps1 wraps the check for people. The base URLs are parameters, so the tests
# (test/ApiDeployment.Tests.ps1) point them at a local fake.
#
# Nothing here prints or returns the API key of the smoke machine, the GitHub token or the value of the smoke secret.

Set-StrictMode -Version Latest

# A module does not see the preference variables of the script that imports it.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$script:DefaultWorkflowPath = '.github/workflows/Platform.Storyteller.Api.Functions.yml'
$script:PackagePrefix = 'storyteller-api-functions-package-'
$script:GitHubRequestTimeoutSeconds = 30
$script:GitHubMaxPages = 10

#region Private helpers

function ConvertFrom-JsonElement {
    # A JSON element as hashtables (case-sensitive keys), arrays and plain values; strings stay strings (ConvertFrom-Json
    # would turn a date-like string into a DateTime).
    [Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseLiteralInitializerForHashtable', '',
        Justification = 'JSON names are case-sensitive; @{} is not.')]
    param([System.Text.Json.JsonElement] $Element)

    switch ($Element.ValueKind) {
        'Object' {
            $table = [System.Collections.Hashtable]::new([System.StringComparer]::Ordinal)
            foreach ($property in $Element.EnumerateObject()) {
                $table[$property.Name] = ConvertFrom-JsonElement -Element $property.Value
            }

            return , $table
        }
        'Array' {
            $items = [System.Collections.Generic.List[object]]::new()
            foreach ($item in $Element.EnumerateArray()) {
                $items.Add((ConvertFrom-JsonElement -Element $item))
            }

            return , $items.ToArray()
        }
        'String' { return $Element.GetString() }
        'Number' {
            $integer = 0L
            if ($Element.TryGetInt64([ref] $integer)) {
                return $integer
            }

            return $Element.GetDouble()
        }
        'True' { return $true }
        'False' { return $false }
        default { return $null }
    }
}

function ConvertFrom-JsonText {
    # Throws when the text is not JSON.
    param([AllowEmptyString()] [string] $Text)

    $document = [System.Text.Json.JsonDocument]::Parse($Text)
    try {
        $value = ConvertFrom-JsonElement -Element $document.RootElement
        return , $value
    }
    finally {
        $document.Dispose()
    }
}

function Get-Field {
    # A member of a dictionary (the JSON above, a hashtable) or of an object (ConvertFrom-Json); $null when missing.
    param([AllowNull()] [object] $Object, [string] $Name)

    if ($null -eq $Object) {
        return $null
    }

    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) {
            return , $Object[$Name]
        }

        return $null
    }

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $null
    }

    return , $property.Value
}

function Invoke-HttpGet {
    # One GET; an answer of any status, or StatusCode 0 with the error when nothing answered (a connection error or a
    # timeout). Only the given headers and a User-Agent (GitHub requires one) are sent. HttpClient, not Invoke-WebRequest:
    # its Timeout covers the whole answer with its body, while -TimeoutSec ends with the headers, so a body that stalls
    # would hold the check, and with it the rollback, past every deadline.
    param(
        [string] $Uri,
        [hashtable] $Headers = @{},
        [int] $TimeoutSeconds
    )

    $client = [System.Net.Http.HttpClient]::new()
    $response = $null
    try {
        $client.Timeout = [timespan]::FromSeconds($TimeoutSeconds)
        $null = $client.DefaultRequestHeaders.TryAddWithoutValidation('User-Agent', 'ApiDeployment')
        foreach ($name in $Headers.Keys) {
            $null = $client.DefaultRequestHeaders.TryAddWithoutValidation($name, [string] $Headers[$name])
        }

        # returns once the body is read, too
        $response = $client.GetAsync($Uri).GetAwaiter().GetResult()

        # PowerShell hashtables compare keys case-insensitively, as HTTP header names are.
        $responseHeaders = @{}
        foreach ($header in $response.Headers.GetEnumerator()) {
            $responseHeaders[$header.Key] = @($header.Value) -join ', '
        }

        $body = [System.Text.Encoding]::UTF8.GetString($response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult())
        [pscustomobject]@{ StatusCode = [int] $response.StatusCode; Headers = $responseHeaders; Body = $body; Error = $null }
    }
    catch {
        # the exception of the call, without PowerShell's wrapper around it
        $exception = $_.Exception
        if ($exception -is [System.Management.Automation.MethodInvocationException] -and $exception.InnerException) {
            $exception = $exception.InnerException
        }

        [pscustomobject]@{ StatusCode = 0; Headers = @{}; Body = ''; Error = $exception.Message }
    }
    finally {
        if ($null -ne $response) {
            $response.Dispose()
        }

        $client.Dispose()
    }
}

function Test-TransientAnswer {
    # No answer, a timeout, 5xx, 408 and 429 may pass by themselves; anything else is the answer.
    param([pscustomobject] $Answer)

    $Answer.StatusCode -eq 0 -or $Answer.StatusCode -ge 500 -or $Answer.StatusCode -in 408, 429
}

function Format-Answer {
    # The status with its name and the ErrorCode of the body, never the body itself.
    param([AllowNull()] [pscustomobject] $Answer)

    if ($null -eq $Answer) {
        return 'none'
    }

    if ($Answer.StatusCode -eq 0) {
        return "no answer ($($Answer.Error))"
    }

    # A status the enum doesn't define (499, 520) has no name, and converting it would throw.
    $text = "$($Answer.StatusCode)"
    if ([Enum]::IsDefined([System.Net.HttpStatusCode], [int] $Answer.StatusCode)) {
        $text += " $([System.Net.HttpStatusCode] [int] $Answer.StatusCode)"
    }

    try {
        $errorCode = Get-Field (ConvertFrom-JsonText -Text $Answer.Body) 'ErrorCode'
    }
    catch {
        $errorCode = $null
    }

    if ($errorCode -is [string] -and $errorCode -match '^[A-Za-z0-9_.-]{1,100}$') {
        $text += " (ErrorCode $errorCode)"
    }

    $text
}

function Get-RequestTimeout {
    # The request timeout within what is left of a check's time; the full one for the first attempt of a check that
    # starts after its deadline (every check makes at least one attempt).
    param([System.Diagnostics.Stopwatch] $Clock, [double] $DeadlineSeconds, [int] $RequestTimeoutSeconds)

    $remaining = $DeadlineSeconds - $Clock.Elapsed.TotalSeconds
    if ($remaining -le 0) {
        return $RequestTimeoutSeconds
    }

    [int] [Math]::Max(1, [Math]::Min($RequestTimeoutSeconds, [Math]::Ceiling($remaining)))
}

function Wait-NextAttempt {
    # Waits the retry interval and returns $true, or returns $false when the next attempt would start after the deadline.
    param([System.Diagnostics.Stopwatch] $Clock, [double] $DeadlineSeconds, [double] $RetryIntervalSeconds)

    $remaining = $DeadlineSeconds - $Clock.Elapsed.TotalSeconds
    if ($remaining -le 0 -or $remaining -le $RetryIntervalSeconds) {
        return $false
    }

    if ($RetryIntervalSeconds -gt 0) {
        Start-Sleep -Milliseconds ([int] [Math]::Ceiling($RetryIntervalSeconds * 1000))
    }

    $true
}

function Test-Commit {
    param([AllowNull()] [object] $Value)

    $Value -is [string] -and $Value -match '^[0-9a-fA-F]{40}$'
}

function ConvertTo-ApiBuild {
    # The build of an answer of v1/health/build, or $null when it names no valid commit.
    param([AllowEmptyString()] [string] $Body)

    try {
        $json = ConvertFrom-JsonText -Text $Body
    }
    catch {
        return $null
    }

    $commit = Get-Field $json 'Commit'
    if (-not (Test-Commit $commit)) {
        return $null
    }

    $builtAt = Get-Field $json 'BuiltAt'
    $release = Get-Field $json 'Release'
    [pscustomobject]@{
        Commit  = $commit.ToLowerInvariant()
        BuiltAt = if ($builtAt -is [string] -and $builtAt) { $builtAt } else { $null }
        Release = if ($release -is [string] -and $release) { $release } else { $null }
    }
}

function Get-SmokeRequestPath {
    # @{organization}.{project}.{view}.{annotation key} (the @ optional) as the path of its resolved configuration; the
    # annotation key is everything after the third dot.
    param([string] $SmokeKey)

    $key = $SmokeKey.Trim()
    if ($key.StartsWith('@')) {
        $key = $key.Substring(1)
    }

    $parts = $key.Split('.', 4)
    # The annotation key by its type code and number of names (AnnotationKey.IsValid of the API): a key without its view
    # would have four parts too. The message doesn't repeat the value, which may be the API key by mistake.
    if ($parts.Count -lt 4 -or ($parts | Where-Object { [string]::IsNullOrWhiteSpace($_) }) -or
        $parts[3] -notmatch '^((rst|sbt)(\.[^.]+){1}|(unt|usg|cnt)(\.[^.]+){2}|exe(\.[^.]+){3}|uxe(\.[^.]+){4})$') {
        throw 'The smoke key is not a full key @{organization}.{project}.{view}.{annotation key}. Set STORYTELLER_SMOKE_KEY (or -SmokeKey) to e.g. @42dotnet.deploy-check.default.rst.storyteller-api.'
    }

    $segments = $parts | ForEach-Object { [uri]::EscapeDataString($_) }
    "v1/$($segments[0])/$($segments[1])/$($segments[2])/configuration/$($segments[3])/resolved"
}

function Resolve-JsonPath {
    # The value at a dotted path of the JSON above: Found and Value. A number addresses an item of an array.
    param([AllowNull()] [object] $Json, [string] $Path)

    $current = $Json
    foreach ($segment in $Path.Split('.')) {
        if ($current -is [System.Collections.IDictionary] -and $current.Contains($segment)) {
            $current = $current[$segment]
            continue
        }

        $index = 0
        if ($current -is [System.Collections.IList] -and [int]::TryParse($segment, [ref] $index) -and
            $index -ge 0 -and $index -lt $current.Count) {
            $current = $current[$index]
            continue
        }

        return [pscustomobject]@{ Found = $false; Value = $null }
    }

    [pscustomobject]@{ Found = $true; Value = $current }
}

function Get-SmokeBindingProblem {
    # Why the smoke property is not bound to a secret, or $null when it is: the configuration without its bindings
    # resolved must hold @secret(key) or @(key, secret) there. The resolved value alone can't tell a secret from a literal
    # or a public pair. The message never holds the value, as a literal may be a secret itself.
    param(
        [string] $Uri,
        [hashtable] $Headers,
        [string] $Property,
        [System.Diagnostics.Stopwatch] $Clock,
        [double] $DeadlineSeconds,
        [double] $RetryIntervalSeconds,
        [int] $RequestTimeoutSeconds
    )

    do {
        $answer = Invoke-HttpGet -Uri $Uri -Headers $Headers `
            -TimeoutSeconds (Get-RequestTimeout $Clock $DeadlineSeconds $RequestTimeoutSeconds)
        if ($answer.StatusCode -eq 200) {
            try {
                $content = Get-Field (ConvertFrom-JsonText -Text $answer.Body) 'Content'
            }
            catch {
                $content = $null
            }

            $found = Resolve-JsonPath -Json $content -Path $Property
            if ($found.Found -and $found.Value -is [string] -and
                $found.Value -match '^@(secret\(\s*[\w.]+\s*\)|\(\s*[\w.]+\s*,\s*secret\s*\))\s*$') {
                return $null
            }

            return "'$Property' of the smoke configuration is not bound to a secret: it must be @secret(<key>), or the check proves nothing about the vault."
        }
    } while ((Test-TransientAnswer $answer) -and (Wait-NextAttempt $Clock $DeadlineSeconds $RetryIntervalSeconds))

    "The read of the smoke configuration with its bindings answered $(Format-Answer $answer)."
}

function ConvertTo-Check {
    param([string] $Name, [AllowNull()] [object] $Passed, [string] $Detail)

    [pscustomobject]@{ Name = $Name; Passed = $Passed; Detail = $Detail }
}

function Format-Duration {
    param([System.Diagnostics.Stopwatch] $Clock)

    '{0:0.0} s' -f $Clock.Elapsed.TotalSeconds
}

function Invoke-GitHubGet {
    # A GET of the GitHub REST API; the parsed JSON on 200, $null on 404, and throws otherwise.
    param([string] $Uri, [string] $Token)

    $headers = @{
        'Accept'               = 'application/vnd.github+json'
        'X-GitHub-Api-Version' = '2022-11-28'
        'Authorization'        = "Bearer $Token"
    }

    $answer = Invoke-HttpGet -Uri $Uri -Headers $headers -TimeoutSeconds $script:GitHubRequestTimeoutSeconds
    if ($answer.StatusCode -eq 404) {
        return $null
    }

    if ($answer.StatusCode -ne 200) {
        $path = ([uri] $Uri).PathAndQuery
        throw "GitHub answered $(Format-Answer $answer) to GET $path. Check that the token may read the repository's actions and commits (permissions actions: read and contents: read) and try again."
    }

    try {
        $json = ConvertFrom-JsonText -Text $answer.Body
    }
    catch {
        throw "GitHub answered GET $(([uri] $Uri).PathAndQuery) with a body that is not JSON. Try again."
    }

    return , $json
}

function Get-WorkflowFilePath {
    # The path of a workflow without a @ref suffix.
    param([AllowNull()] [object] $Path)

    if ($Path -isnot [string]) {
        return ''
    }

    ($Path -split '@', 2)[0].Trim()
}

function Format-Commit {
    # A commit as a short code span linked to GitHub.
    param([AllowNull()] [string] $Commit, [string] $Repository)

    if (-not $Commit) {
        return 'unknown'
    }

    if ($Commit -notmatch '^[0-9a-fA-F]{7,40}$') {
        return "``$(Format-Cell $Commit)``"
    }

    $short = $Commit.Substring(0, [Math]::Min(10, $Commit.Length))
    "[``$short``](https://github.com/$Repository/commit/$Commit)"
}

function Format-Cell {
    # Text that stays in one cell of a Markdown table.
    param([AllowNull()] [object] $Text)

    ("$Text" -replace '\r?\n', ' ').Replace('|', '\|')
}

function Format-Time {
    # A time of a check result: a string as it is (Test-ApiDeployment writes ISO 8601), a date (ConvertFrom-Json of the
    # result file makes one) in UTC.
    param([AllowNull()] [object] $Value)

    if ($Value -is [datetime]) {
        return $Value.ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss') + ' UTC'
    }

    if ($Value -is [datetimeoffset]) {
        return $Value.UtcDateTime.ToString('yyyy-MM-dd HH:mm:ss') + ' UTC'
    }

    $parsed = [datetimeoffset]::MinValue
    if ($Value -is [string] -and [datetimeoffset]::TryParse($Value, [cultureinfo]::InvariantCulture,
            [System.Globalization.DateTimeStyles]::AssumeUniversal, [ref] $parsed)) {
        return $parsed.UtcDateTime.ToString('yyyy-MM-dd HH:mm:ss') + ' UTC'
    }

    "$Value"
}

function Format-Release {
    param([AllowNull()] [object] $Release, [string] $SentryOrganization)

    if ($Release -isnot [string] -or -not $Release) {
        return 'not reported (error reporting is off, or the check did not reach the build)'
    }

    if ($SentryOrganization -and $SentryOrganization -match '^[A-Za-z0-9_-]+$') {
        $url = "https://$($SentryOrganization.ToLowerInvariant()).sentry.io/releases/$([uri]::EscapeDataString($Release))/"
        return "[``$(Format-Cell $Release)``]($url)"
    }

    "``$(Format-Cell $Release)``"
}

function Format-CheckTable {
    param([object] $CheckResult)

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('| Check | Result | Detail |')
    $lines.Add('|---|---|---|')
    $checks = Get-Field $CheckResult 'Checks'
    foreach ($check in @($checks)) {
        if ($null -eq $check) {
            continue
        }

        $passed = Get-Field $check 'Passed'
        $outcome = if ($null -eq $passed) { 'Not run' } elseif ($passed) { 'Passed' } else { '**Failed**' }
        $lines.Add("| $(Format-Cell (Get-Field $check 'Name')) | $outcome | $(Format-Cell (Get-Field $check 'Detail')) |")
    }

    $lines
}

#endregion

function Get-ApiBuild {
    <#
    .SYNOPSIS
        The build that the Storyteller API runs: GET <base>/v1/health/build.

    .DESCRIPTION
        Returns { Commit, BuiltAt, Release } on 200 (Commit in lower case, BuiltAt and Release $null when the API does
        not report them), and $null on 404 (a build that predates the endpoint), on a 200 without a valid commit, or
        when no attempt got an answer (a connection error, a timeout or 5xx on every attempt). Sends no Authorization.

    .PARAMETER BaseUrl
        The base of the API, e.g. https://api.2s.42for.net/api (with or without a trailing /).

    .PARAMETER Attempts
        How many times to ask before giving up; a cold API may not answer the first time.

    .PARAMETER RequestTimeoutSeconds
        The timeout of one request.

    .PARAMETER RetryIntervalSeconds
        The pause between attempts.

    .EXAMPLE
        $previous = Get-ApiBuild -BaseUrl https://api.2s.42for.net/api
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $BaseUrl,

        [ValidateRange(1, 100)]
        [int] $Attempts = 3,

        [ValidateRange(1, 600)]
        [int] $RequestTimeoutSeconds = 30,

        [ValidateRange(0, 600)]
        [double] $RetryIntervalSeconds = 5
    )

    $uri = $BaseUrl.TrimEnd('/') + '/v1/health/build'
    $last = $null
    for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
        if ($attempt -gt 1 -and $RetryIntervalSeconds -gt 0) {
            Start-Sleep -Milliseconds ([int] [Math]::Ceiling($RetryIntervalSeconds * 1000))
        }

        $answer = Invoke-HttpGet -Uri $uri -TimeoutSeconds $RequestTimeoutSeconds
        if ($answer.StatusCode -eq 404) {
            Write-Verbose "$uri answered 404: the running build predates the endpoint or doesn't know its commit."
            return $null
        }

        if ($answer.StatusCode -eq 200) {
            $build = ConvertTo-ApiBuild -Body $answer.Body
            if ($null -eq $build) {
                Write-Warning "$uri answered 200 without a valid commit; the running build is taken as unknown."
            }

            return $build
        }

        $last = $answer
        Write-Verbose "Attempt $attempt of ${Attempts}: $(Format-Answer $answer)"
    }

    Write-Warning "No build answered at $uri after $Attempts attempt(s); the last answer: $(Format-Answer $last)."
    return $null
}

function Find-ApiPackage {
    <#
    .SYNOPSIS
        The package of a commit that the deployment workflow built: the artifact
        storyteller-api-functions-package-<commit>.

    .DESCRIPTION
        Lists the repository's artifacts of that name and keeps one only when:

        - it is not expired, and its expires_at is not earlier than now + -MinimumLifetime (an expires_at that is not
          a date passes only without a minimum lifetime);
        - its run's branch is main and the run is of the repository itself (no fork);
        - the run (GET /repos/{repo}/actions/runs/{id}) is of the workflow -WorkflowPath (any @ref suffix ignored) with
          the event push or workflow_dispatch;
        - the run's head commit (workflow_run.head_sha) is on main: GET /repos/{repo}/compare/{head_sha}...main answers
          the status ahead (main is ahead of it) or identical (it is main). A run on a tag named main has the branch
          main too, so the branch alone doesn't prove it; a 404, behind or diverged skips the artifact. Asked once per
          head commit.

        A package uploaded by a pull request, another branch, a tag, a fork or another workflow under the same name is
        never returned. The newest by created_at wins.

        Returns { Name, ArtifactId, RunId, CreatedAt, ExpiresAt } or $null. Throws when GitHub refuses or fails a
        request (the token needs actions: read and contents: read).

    .PARAMETER Repository
        owner/name, e.g. akobr/mono.me (github.repository).

    .PARAMETER Commit
        The full commit (40 hex characters).

    .PARAMETER Token
        A GitHub token that may read the repository's actions (github.token with actions: read).

    .PARAMETER ApiUrl
        The GitHub REST API (github.api_url).

    .PARAMETER WorkflowPath
        The workflow whose runs may hold the package.

    .PARAMETER MinimumLifetime
        How long the package must still be kept, e.g. while a deployment waits for its approval; none by default.

    .EXAMPLE
        Find-ApiPackage -Repository akobr/mono.me -Commit $commit -Token $env:GITHUB_TOKEN

    .EXAMPLE
        Find-ApiPackage -Repository akobr/mono.me -Commit $commit -Token $env:GITHUB_TOKEN -MinimumLifetime ([timespan]::FromDays(2))
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
        [string] $Repository,

        [Parameter(Mandatory)]
        [ValidatePattern('^[0-9a-fA-F]{40}$')]
        [string] $Commit,

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Token,

        [ValidateNotNullOrEmpty()]
        [string] $ApiUrl = 'https://api.github.com',

        [ValidateNotNullOrEmpty()]
        [string] $WorkflowPath = $script:DefaultWorkflowPath,

        [ValidateScript({ $_ -ge [timespan]::Zero }, ErrorMessage = 'The minimum lifetime must not be negative.')]
        [timespan] $MinimumLifetime = [timespan]::Zero
    )

    $name = $script:PackagePrefix + $Commit.ToLowerInvariant()
    $api = $ApiUrl.TrimEnd('/')
    $expectedPath = Get-WorkflowFilePath $WorkflowPath

    $artifacts = [System.Collections.Generic.List[object]]::new()
    for ($page = 1; $page -le $script:GitHubMaxPages; $page++) {
        $uri = "$api/repos/$Repository/actions/artifacts?name=$([uri]::EscapeDataString($name))&per_page=100&page=$page"
        $list = Invoke-GitHubGet -Uri $uri -Token $Token
        $listed = Get-Field $list 'artifacts'
        $items = @($listed | Where-Object { $null -ne $_ })
        foreach ($item in $items) {
            $artifacts.Add($item)
        }

        $total = Get-Field $list 'total_count'
        if ($items.Count -lt 100 -or ($total -is [long] -and $artifacts.Count -ge $total)) {
            break
        }
    }

    $keepUntil = [datetimeoffset]::UtcNow.Add($MinimumLifetime)
    $runs = @{}
    $comparisons = @{}
    $candidates = foreach ($artifact in $artifacts) {
        $run = Get-Field $artifact 'workflow_run'
        $runId = Get-Field $run 'id'
        $repositoryId = Get-Field $run 'repository_id'
        $headRepositoryId = Get-Field $run 'head_repository_id'
        $artifactId = Get-Field $artifact 'id'

        if ((Get-Field $artifact 'name') -cne $name -or (Get-Field $artifact 'expired') -ne $false -or
            $runId -isnot [long] -or $artifactId -isnot [long] -or (Get-Field $run 'head_branch') -cne 'main' -or
            $repositoryId -isnot [long] -or $headRepositoryId -isnot [long] -or $repositoryId -ne $headRepositoryId) {
            Write-Verbose "Artifact $artifactId skipped: expired, of another branch or of a fork."
            continue
        }

        # GitHub may mark an artifact expired late; and a package that expires while a deployment waits is no use.
        $expiresAt = Get-Field $artifact 'expires_at'
        $expires = [datetimeoffset]::MinValue
        if ($expiresAt -is [string] -and [datetimeoffset]::TryParse($expiresAt, [cultureinfo]::InvariantCulture,
                [System.Globalization.DateTimeStyles]::AssumeUniversal, [ref] $expires)) {
            if ($expires -lt $keepUntil) {
                Write-Verbose "Artifact $artifactId skipped: it expires at $expiresAt, before $($keepUntil.ToString('o'))."
                continue
            }
        }
        elseif ($MinimumLifetime -gt [timespan]::Zero) {
            Write-Verbose "Artifact $artifactId skipped: its expiry '$expiresAt' is not a date, so it may not last $MinimumLifetime."
            continue
        }

        if (-not $runs.ContainsKey($runId)) {
            $runs[$runId] = Invoke-GitHubGet -Uri "$api/repos/$Repository/actions/runs/$runId" -Token $Token
        }

        $details = $runs[$runId]
        $runPath = Get-WorkflowFilePath (Get-Field $details 'path')
        $runEvent = Get-Field $details 'event'
        if ($null -eq $details -or $runPath -cne $expectedPath -or $runEvent -notin 'push', 'workflow_dispatch') {
            Write-Verbose "Artifact $artifactId skipped: run $runId is of '$runPath' ($runEvent), not of $expectedPath on push or workflow_dispatch."
            continue
        }

        # A run on a tag named main has the branch main too: its head commit must be on main (main or an ancestor of it).
        $headSha = Get-Field $run 'head_sha'
        if (-not (Test-Commit $headSha)) {
            Write-Verbose "Artifact $artifactId skipped: run $runId names no head commit."
            continue
        }

        $headSha = $headSha.ToLowerInvariant()
        if (-not $comparisons.ContainsKey($headSha)) {
            # base...head with base = the run's head: ahead when main is ahead of it, identical when it is main.
            $comparison = Invoke-GitHubGet -Uri "$api/repos/$Repository/compare/${headSha}...main?per_page=1" -Token $Token
            $status = Get-Field $comparison 'status'
            $comparisons[$headSha] = if ($null -eq $comparison) { 'not found (404)' } elseif ($status -is [string]) { $status } else { 'unknown' }
        }

        if ($comparisons[$headSha] -cnotin 'ahead', 'identical') {
            Write-Verbose "Artifact $artifactId skipped: the head $headSha of run $runId is not on main (compare with main: $($comparisons[$headSha]))."
            continue
        }

        $createdAt = Get-Field $artifact 'created_at'
        $created = [datetimeoffset]::MinValue
        if ($createdAt -isnot [string] -or -not [datetimeoffset]::TryParse($createdAt, [cultureinfo]::InvariantCulture,
                [System.Globalization.DateTimeStyles]::AssumeUniversal, [ref] $created)) {
            $created = [datetimeoffset]::MinValue
        }

        [pscustomobject]@{
            Name       = $name
            ArtifactId = $artifactId
            RunId      = $runId
            CreatedAt  = $createdAt
            ExpiresAt  = $expiresAt
            Created    = $created
        }
    }

    $newest = @($candidates) | Where-Object { $null -ne $_ } | Sort-Object -Property Created -Descending | Select-Object -First 1
    if ($null -eq $newest) {
        return $null
    }

    $newest | Select-Object -Property Name, ArtifactId, RunId, CreatedAt, ExpiresAt
}

function Test-ApiCommitSuperseded {
    <#
    .SYNOPSIS
        Whether production already runs a later commit than the one about to be deployed.

    .DESCRIPTION
        Deployments take their turn by when they get to the deploy job, not by commit: a run whose tests took longer, or
        that was run again, may come after a newer one. Compares the two commits on GitHub; $true when -RunningCommit has
        -Commit in its history and is not the same. $false for the same commit, a newer one, and a running commit that
        GitHub doesn't know or that is on another line (a build deployed by hand). Throws when GitHub refuses or fails.

    .PARAMETER Commit
        The full commit about to be deployed.

    .PARAMETER RunningCommit
        The full commit that runs (Get-ApiBuild).

    .PARAMETER Repository
        owner/name (github.repository).

    .PARAMETER Token
        A GitHub token that may read the repository's contents.

    .PARAMETER ApiUrl
        The GitHub REST API (github.api_url).

    .EXAMPLE
        Test-ApiCommitSuperseded -Commit $commit -RunningCommit $build.Commit -Repository akobr/mono.me -Token $env:GITHUB_TOKEN
    #>
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)]
        [ValidatePattern('^[0-9a-fA-F]{40}$')]
        [string] $Commit,

        [Parameter(Mandatory)]
        [ValidatePattern('^[0-9a-fA-F]{40}$')]
        [string] $RunningCommit,

        [Parameter(Mandatory)]
        [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
        [string] $Repository,

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Token,

        [ValidateNotNullOrEmpty()]
        [string] $ApiUrl = 'https://api.github.com'
    )

    $range = "$($Commit.ToLowerInvariant())...$($RunningCommit.ToLowerInvariant())"
    $comparison = Invoke-GitHubGet -Uri "$($ApiUrl.TrimEnd('/'))/repos/$Repository/compare/${range}?per_page=1" -Token $Token
    (Get-Field $comparison 'status') -ceq 'ahead'
}

function Assert-ApiSmokeSetting {
    <#
    .SYNOPSIS
        Throws when the smoke key or the API key of the smoke machine can't make a check; calls nothing.

    .DESCRIPTION
        Checks what is given: -SmokeKey must be a full key, -SmokeApiKey have the form of an AccessKey. Whether they
        work is what Test-ApiDeployment finds out.

    .PARAMETER SmokeKey
        @{organization}.{project}.{view}.{annotation key}, the @ optional.

    .PARAMETER SmokeApiKey
        The API key of the smoke machine.

    .EXAMPLE
        Assert-ApiSmokeSetting -SmokeKey $env:STORYTELLER_SMOKE_KEY -SmokeApiKey $key
    #>
    [CmdletBinding()]
    param([string] $SmokeKey, [securestring] $SmokeApiKey)

    if ($PSBoundParameters.ContainsKey('SmokeKey')) {
        $null = Get-SmokeRequestPath -SmokeKey $SmokeKey
    }

    if ($PSBoundParameters.ContainsKey('SmokeApiKey')) {
        $plain = [System.Net.NetworkCredential]::new('', $SmokeApiKey).Password
        # the form of StructuredApiKey of the API, which a machine's id or a key with whitespace doesn't have
        $usable = $plain -cmatch '^2s\.[A-Za-z0-9_-]+=*\.\S+$'
        $plain = $null
        if (-not $usable) {
            throw 'The API key of the smoke machine is not an AccessKey (2s.<machine>.<secret>, without whitespace). Set STORYTELLER_SMOKE_API_KEY (or -SmokeApiKey) to the key of the smoke machine alone.'
        }
    }
}

function Test-ApiDeployment {
    <#
    .SYNOPSIS
        The check of a deployment of the Storyteller API: it runs, it runs the commit, and it reads a secret.

    .DESCRIPTION
        Three checks in order; a check after a failed one is reported as not run (Passed $null):

        1. Availability: GET <base>/v1/auth/configuration until it answers 200 with Provider = -ExpectedProvider, for up
           to -TimeoutSeconds. Timeouts, connection errors, 5xx, 408 and 429 are retried; another provider or another
           answer fails at once.
        2. Build: GET <base>/v1/health/build until Commit is -ExpectedCommit, within the same -TimeoutSeconds (an
           instance of the old build may still answer for a moment). 404 fails at once: the build predates the
           endpoint. With -SkipBuildCheck it is not asked: the check is reported as skipped (Passed $null) and doesn't
           count.
        3. Smoke read: GET <base>/v1/{organization}/{project}/{view}/configuration/{annotation key}/resolved with
           Authorization: ApiKey <key>. Passes on 200 without X-2S-Secrets-Withheld whose Content holds, at
           -SmokeProperty, a non-empty string that doesn't start with @. Fails at once on X-2S-Secrets-Withheld, a
           missing property, an unresolved expression and other 4xx (401, 403, 404); retries timeouts and 5xx (e.g. 503
           KeyEncryptionUnavailable) for up to -SmokeTimeoutSeconds. Then the same configuration without /resolved must
           hold @secret(<key>) (or @(<key>, secret)) at -SmokeProperty: a literal or a public pair proves nothing.

        The smoke read is taken to come from the build of check 2: the app updates with Flex Consumption's default
        strategy, Recreate, which runs one version at a time. With RollingUpdate that would no longer hold.

        Returns { Passed, ExpectedCommit, RunningCommit, BuiltAt, Release, StartedAt, FinishedAt,
        Checks: [ { Name, Passed, Detail } ] }; Passed is true when every check passed, the build check skipped by
        -SkipBuildCheck aside. Neither the API key nor the secret's value is ever printed or returned. Throws before any
        request when the parameters can't make a check: no -ExpectedCommit without -SkipBuildCheck, a smoke key that is
        not a full key, an API key that is not an AccessKey.

    .PARAMETER BaseUrl
        The base of the API (with or without a trailing /).

    .PARAMETER ExpectedCommit
        The full commit (40 hex characters) that should run. Required unless -SkipBuildCheck.

    .PARAMETER SkipBuildCheck
        Doesn't ask v1/health/build: for a check by hand of a build that predates the endpoint (a rollback by hand to a
        commit from before 424-395). The result then says nothing about the commit that runs.

    .PARAMETER ExpectedProvider
        The identity provider the API must report.

    .PARAMETER SmokeKey
        The full key of the smoke configuration, @{organization}.{project}.{view}.{annotation key} (the @ optional).

    .PARAMETER SmokeProperty
        The dotted path of the bound secret in the configuration's content; secret when empty.

    .PARAMETER SmokeApiKey
        The API key of the smoke machine (Annotation.Read, Configuration.Read, Secrets.Read).

    .PARAMETER TimeoutSeconds
        How long the availability and build checks may take together.

    .PARAMETER SmokeTimeoutSeconds
        How long the smoke read may retry timeouts and 5xx.

    .PARAMETER RetryIntervalSeconds
        The pause between attempts.

    .PARAMETER RequestTimeoutSeconds
        The timeout of one request.

    .EXAMPLE
        $result = Test-ApiDeployment -ExpectedCommit $commit -SmokeKey $env:STORYTELLER_SMOKE_KEY -SmokeApiKey $key

    .EXAMPLE
        $result = Test-ApiDeployment -SkipBuildCheck -SmokeKey $env:STORYTELLER_SMOKE_KEY -SmokeApiKey $key
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [ValidateNotNullOrEmpty()]
        [string] $BaseUrl = 'https://api.2s.42for.net/api',

        # Required unless -SkipBuildCheck (checked in the body: a parameter can't be mandatory by another one's absence).
        [ValidatePattern('^[0-9a-fA-F]{40}$')]
        [string] $ExpectedCommit,

        [switch] $SkipBuildCheck,

        [ValidateNotNullOrEmpty()]
        [string] $ExpectedProvider = 'AuthKit',

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $SmokeKey,

        [string] $SmokeProperty = 'secret',

        [Parameter(Mandatory)]
        [securestring] $SmokeApiKey,

        [ValidateRange(1, 3600)]
        [int] $TimeoutSeconds = 300,

        [ValidateRange(1, 3600)]
        [int] $SmokeTimeoutSeconds = 60,

        [ValidateRange(0, 600)]
        [double] $RetryIntervalSeconds = 10,

        [ValidateRange(1, 600)]
        [int] $RequestTimeoutSeconds = 30
    )

    # All are checked before anything is called.
    if (-not $SkipBuildCheck -and -not $ExpectedCommit) {
        throw 'No expected commit: pass -ExpectedCommit with the full commit (40 hex characters) that should run, or -SkipBuildCheck to check a build that predates GET v1/health/build without its commit.'
    }

    Assert-ApiSmokeSetting -SmokeKey $SmokeKey -SmokeApiKey $SmokeApiKey
    $smokePath = Get-SmokeRequestPath -SmokeKey $SmokeKey
    if ([string]::IsNullOrWhiteSpace($SmokeProperty)) {
        $SmokeProperty = 'secret'
    }

    $base = $BaseUrl.TrimEnd('/')
    $expected = if ($ExpectedCommit) { $ExpectedCommit.ToLowerInvariant() } else { $null }
    $startedAt = [datetimeoffset]::UtcNow
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $checks = [System.Collections.Generic.List[object]]::new()
    $runningCommit = $null
    $builtAt = $null
    $release = $null

    # 1. Availability
    $uri = "$base/v1/auth/configuration"
    $attempts = 0
    $last = $null
    $check = $null
    do {
        $attempts++
        $answer = Invoke-HttpGet -Uri $uri -TimeoutSeconds (Get-RequestTimeout $clock $TimeoutSeconds $RequestTimeoutSeconds)
        $last = $answer
        if ($answer.StatusCode -eq 200) {
            try {
                $provider = Get-Field (ConvertFrom-JsonText -Text $answer.Body) 'Provider'
            }
            catch {
                $provider = $null
            }

            if ($provider -is [string] -and $provider -ceq $ExpectedProvider) {
                $check = ConvertTo-Check 'Availability' $true "v1/auth/configuration answered 200 with the provider $provider (attempt $attempts, $(Format-Duration $clock))."
            }
            else {
                $check = ConvertTo-Check 'Availability' $false "v1/auth/configuration answered 200 with the provider '$(Format-Cell $provider)', not '$ExpectedProvider': check the Function App's settings (main.bicep)."
            }

            break
        }

        if (-not (Test-TransientAnswer $answer)) {
            $check = ConvertTo-Check 'Availability' $false "v1/auth/configuration answered $(Format-Answer $answer)."
            break
        }
    } while (Wait-NextAttempt $clock $TimeoutSeconds $RetryIntervalSeconds)

    if ($null -eq $check) {
        $check = ConvertTo-Check 'Availability' $false "v1/auth/configuration did not answer 200 within $TimeoutSeconds s ($attempts attempt(s)); the last answer: $(Format-Answer $last)."
    }

    $checks.Add($check)

    # 2. Build; skipped, the smoke read still follows a passed availability check.
    if ($SkipBuildCheck) {
        $checks.Add((ConvertTo-Check 'Build' $null 'Skipped (-SkipBuildCheck): the commit of the running build is not checked.'))
    }
    elseif ($check.Passed) {
        $uri = "$base/v1/health/build"
        $attempts = 0
        $last = $null
        $check = $null
        do {
            $attempts++
            $answer = Invoke-HttpGet -Uri $uri -TimeoutSeconds (Get-RequestTimeout $clock $TimeoutSeconds $RequestTimeoutSeconds)
            $last = $answer
            if ($answer.StatusCode -eq 200) {
                $build = ConvertTo-ApiBuild -Body $answer.Body
                if ($null -eq $build) {
                    $check = ConvertTo-Check 'Build' $false 'v1/health/build answered 200 without a valid commit.'
                    break
                }

                $runningCommit = $build.Commit
                $builtAt = $build.BuiltAt
                $release = $build.Release
                if ($runningCommit -ceq $expected) {
                    $built = if ($builtAt) { ", built at $builtAt" } else { '' }
                    $check = ConvertTo-Check 'Build' $true "Production runs $expected$built (attempt $attempts, $(Format-Duration $clock))."
                    break
                }
            }
            elseif ($answer.StatusCode -eq 404) {
                $check = ConvertTo-Check 'Build' $false 'v1/health/build answered 404: the running build predates the endpoint, or does not know its commit.'
                break
            }
            elseif (-not (Test-TransientAnswer $answer)) {
                $check = ConvertTo-Check 'Build' $false "v1/health/build answered $(Format-Answer $answer)."
                break
            }
        } while (Wait-NextAttempt $clock $TimeoutSeconds $RetryIntervalSeconds)

        if ($null -eq $check) {
            $detail = if ($runningCommit) {
                "Production runs $runningCommit, not $expected (after $TimeoutSeconds s, $attempts attempt(s))."
            }
            else {
                "v1/health/build did not answer within $TimeoutSeconds s ($attempts attempt(s)); the last answer: $(Format-Answer $last)."
            }

            $check = ConvertTo-Check 'Build' $false $detail
        }

        $checks.Add($check)
    }
    else {
        $checks.Add((ConvertTo-Check 'Build' $null 'Not run: the availability check failed.'))
    }

    # 3. Smoke read
    if ($check.Passed) {
        $uri = "$base/$smokePath"
        $smokeClock = [System.Diagnostics.Stopwatch]::StartNew()
        $attempts = 0
        $last = $null
        $check = $null
        $plain = [System.Net.NetworkCredential]::new('', $SmokeApiKey).Password
        try {
            $headers = @{ Authorization = "ApiKey $plain" }
            do {
                $attempts++
                $answer = Invoke-HttpGet -Uri $uri -Headers $headers `
                    -TimeoutSeconds (Get-RequestTimeout $smokeClock $SmokeTimeoutSeconds $RequestTimeoutSeconds)
                if ($answer.StatusCode -eq 0) {
                    # never let the key reach a message
                    $answer.Error = $answer.Error.Replace($plain, '***')
                }

                $last = $answer
                if ($answer.StatusCode -eq 200) {
                    $withheld = $answer.Headers['X-2S-Secrets-Withheld']
                    if ($withheld) {
                        $check = ConvertTo-Check 'Smoke read' $false "The secrets were withheld (X-2S-Secrets-Withheld: $(Format-Cell $withheld)): the key/value policy of the smoke configuration's project must deliver secrets to API-key machines (sform story kv policy set --require-mtls false)."
                        break
                    }

                    try {
                        $content = Get-Field (ConvertFrom-JsonText -Text $answer.Body) 'Content'
                    }
                    catch {
                        $content = $null
                    }

                    $found = Resolve-JsonPath -Json $content -Path $SmokeProperty
                    if (-not $found.Found) {
                        $check = ConvertTo-Check 'Smoke read' $false "The configuration has no '$SmokeProperty' in its content: check STORYTELLER_SMOKE_PROPERTY and the configuration of $SmokeKey."
                    }
                    elseif ($found.Value -isnot [string] -or -not $found.Value) {
                        $check = ConvertTo-Check 'Smoke read' $false "'$SmokeProperty' of the configuration is not a non-empty string."
                    }
                    elseif ($found.Value.StartsWith('@')) {
                        $check = ConvertTo-Check 'Smoke read' $false "'$SmokeProperty' was not resolved: it is still an @ expression (the pair is missing, public, or not readable by the machine)."
                    }
                    else {
                        $problem = Get-SmokeBindingProblem -Uri ($uri -replace '/resolved$', '') -Headers $headers `
                            -Property $SmokeProperty -Clock $smokeClock -DeadlineSeconds $SmokeTimeoutSeconds `
                            -RetryIntervalSeconds $RetryIntervalSeconds -RequestTimeoutSeconds $RequestTimeoutSeconds
                        $check = if ($problem) {
                            ConvertTo-Check 'Smoke read' $false $problem.Replace($plain, '***')
                        }
                        else {
                            ConvertTo-Check 'Smoke read' $true "The secret bound at '$SmokeProperty' resolved (attempt $attempts, $(Format-Duration $smokeClock)); its value is not shown."
                        }
                    }

                    $found = $null
                    $content = $null
                    $answer = $null
                    $last = $null
                    break
                }

                if (-not (Test-TransientAnswer $answer)) {
                    $hint = switch ($answer.StatusCode) {
                        401 { ': the API key is not valid (a reset machine, or another deployment).' }
                        403 { ': the machine may not read the configuration or its secrets (it needs Configuration.Read and Secrets.Read).' }
                        404 { ': the configuration does not exist (check STORYTELLER_SMOKE_KEY).' }
                        default { '.' }
                    }

                    $check = ConvertTo-Check 'Smoke read' $false "The resolved read of the smoke configuration answered $(Format-Answer $answer)$hint"
                    break
                }
            } while (Wait-NextAttempt $smokeClock $SmokeTimeoutSeconds $RetryIntervalSeconds)
        }
        finally {
            $plain = $null
            $headers = $null
        }

        if ($null -eq $check) {
            $check = ConvertTo-Check 'Smoke read' $false "The resolved read of the smoke configuration did not answer 200 within $SmokeTimeoutSeconds s ($attempts attempt(s)); the last answer: $(Format-Answer $last)."
        }

        $checks.Add($check)
    }
    else {
        $failed = if ($checks[1].Passed -eq $false) { 'build' } else { 'availability' }
        $checks.Add((ConvertTo-Check 'Smoke read' $null "Not run: the $failed check failed."))
    }

    # A build check skipped by -SkipBuildCheck is the one check whose $null doesn't fail the result.
    $counted = @($checks | Where-Object { -not ($SkipBuildCheck -and $_.Name -ceq 'Build') })
    [pscustomobject]@{
        Passed         = -not ($counted | Where-Object { $_.Passed -ne $true })
        ExpectedCommit = $expected
        RunningCommit  = $runningCommit
        BuiltAt        = $builtAt
        Release        = $release
        StartedAt      = $startedAt.ToString('o')
        FinishedAt     = [datetimeoffset]::UtcNow.ToString('o')
        Checks         = $checks.ToArray()
    }
}

function Wait-ApiDeploymentEnd {
    <#
    .SYNOPSIS
        Waits until the app's latest deployment has ended, before a rollback starts another one.

    .DESCRIPTION
        az functionapp deployment source config-zip also fails when only the CLI gave up waiting, while the deployment goes
        on: a rollback would be refused (409), or the new build would finish after it. Reads the status of the latest
        deployment until it has ended (failed, succeeded, partly succeeded or cancelled).

        Returns { Ended, Detail } and never throws: a status that can't be read (3 times in a row) or a deployment that is
        still running at the deadline must not keep a rollback from being tried.

    .PARAMETER StatusUrl
        https://<scm host>/api/deployments/latest, which the CLI reads too.

    .PARAMETER Token
        An Entra token for https://appservice.azure.com.

    .PARAMETER TimeoutSeconds
        How long to wait.

    .PARAMETER RetryIntervalSeconds
        The pause between reads.

    .PARAMETER RequestTimeoutSeconds
        The timeout of one read.

    .EXAMPLE
        Wait-ApiDeploymentEnd -StatusUrl "https://$scmHost/api/deployments/latest" -Token $token
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $StatusUrl,

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Token,

        [ValidateRange(1, 3600)]
        [int] $TimeoutSeconds = 600,

        [ValidateRange(0, 600)]
        [double] $RetryIntervalSeconds = 10,

        [ValidateRange(1, 600)]
        [int] $RequestTimeoutSeconds = 30
    )

    # 0 pending, 1 building, 2 deploying and 5 (cancelled, another one is in progress) go on
    $ended = @{ '-1' = 'was cancelled'; '3' = 'failed'; '4' = 'succeeded'; '6' = 'partly succeeded' }
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $unreadable = 0
    do {
        $answer = Invoke-HttpGet -Uri $StatusUrl -Headers @{ Authorization = "Bearer $Token" } `
            -TimeoutSeconds (Get-RequestTimeout $clock $TimeoutSeconds $RequestTimeoutSeconds)
        $status = $null
        if ($answer.StatusCode -in 200, 202) {
            try {
                $status = Get-Field (ConvertFrom-JsonText -Text $answer.Body) 'status'
            }
            catch {
                $status = $null
            }
        }

        if ($status -is [long]) {
            $unreadable = 0
            if ($ended.ContainsKey("$status")) {
                return [pscustomobject]@{ Ended = $true; Detail = "The deployment $($ended["$status"]) (after $(Format-Duration $clock))." }
            }
        }
        else {
            $unreadable++
            if ($unreadable -ge 3) {
                return [pscustomobject]@{ Ended = $false; Detail = "The status of the deployment can't be read; the last answer: $((Format-Answer $answer).Replace($Token, '***'))." }
            }
        }
    } while (Wait-NextAttempt $clock $TimeoutSeconds $RetryIntervalSeconds)

    [pscustomobject]@{ Ended = $false; Detail = "The deployment is still running after $TimeoutSeconds s." }
}

function Get-ApiRollbackPlan {
    <#
    .SYNOPSIS
        What to put back after a failed deployment of the Storyteller API.

    .DESCRIPTION
        Returns { Action, Commit, PackageRunId, Reason }, where Action is:

        - None: no previous commit is known (the build before had no v1/health/build or didn't answer), or the previous
          commit is the deployed one (nothing to put back);
        - Redeploy: the workflow's package of the previous commit (Find-ApiPackage) exists; PackageRunId is its run;
        - Unavailable: no package of the previous commit exists (older than its retention, or never built by the
          workflow); the reason says how to deploy it again by hand. Also when the lookup fails.

    .PARAMETER PreviousCommit
        The commit that ran before the deployment (Get-ApiBuild), empty when unknown.

    .PARAMETER Commit
        The commit that was deployed.

    .PARAMETER Repository
        owner/name (github.repository).

    .PARAMETER Token
        A GitHub token that may read the repository's actions.

    .PARAMETER ApiUrl
        The GitHub REST API (github.api_url).

    .PARAMETER WorkflowPath
        The deployment workflow.

    .EXAMPLE
        $plan = Get-ApiRollbackPlan -PreviousCommit $previous -Commit $commit -Repository akobr/mono.me -Token $env:GITHUB_TOKEN
    #>
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [AllowNull()]
        [AllowEmptyString()]
        [string] $PreviousCommit,

        [Parameter(Mandatory)]
        [ValidatePattern('^[0-9a-fA-F]{40}$')]
        [string] $Commit,

        [Parameter(Mandatory)]
        [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
        [string] $Repository,

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Token,

        [ValidateNotNullOrEmpty()]
        [string] $ApiUrl = 'https://api.github.com',

        [ValidateNotNullOrEmpty()]
        [string] $WorkflowPath = $script:DefaultWorkflowPath
    )

    if ([string]::IsNullOrWhiteSpace($PreviousCommit)) {
        return [pscustomobject]@{
            Action       = 'None'
            Commit       = $null
            PackageRunId = $null
            Reason       = 'No previous build is known; roll back by hand (runbook, Rolling back the API).'
        }
    }

    $previous = $PreviousCommit.Trim().ToLowerInvariant()
    if (-not (Test-Commit $previous)) {
        throw "The previous commit '$PreviousCommit' is not a full commit (40 hex characters). Pass the Commit of Get-ApiBuild, or an empty string when it is unknown."
    }

    if ($previous -ceq $Commit.ToLowerInvariant()) {
        return [pscustomobject]@{
            Action       = 'None'
            Commit       = $previous
            PackageRunId = $null
            Reason       = "The previous build is the deployed commit ${previous}: there is nothing to put back."
        }
    }

    $workflowFile = Split-Path -Leaf (Get-WorkflowFilePath $WorkflowPath)
    $byHand = "run the workflow by hand with that commit as ref, which tests and builds it again: gh workflow run $workflowFile --ref main -f ref=$previous"
    try {
        $package = Find-ApiPackage -Repository $Repository -Commit $previous -Token $Token -ApiUrl $ApiUrl -WorkflowPath $WorkflowPath
    }
    catch {
        return [pscustomobject]@{
            Action       = 'Unavailable'
            Commit       = $previous
            PackageRunId = $null
            Reason       = "The package of $previous could not be looked up ($($_.Exception.Message)); $byHand"
        }
    }

    if ($null -eq $package) {
        return [pscustomobject]@{
            Action       = 'Unavailable'
            Commit       = $previous
            PackageRunId = $null
            Reason       = "No package of $previous is available (older than 30 days, or never built by the workflow); $byHand"
        }
    }

    [pscustomobject]@{
        Action       = 'Redeploy'
        Commit       = $previous
        PackageRunId = $package.RunId
        Reason       = "The package of $previous from run $($package.RunId) is deployed again."
    }
}

function Format-ApiDeploymentSummary {
    <#
    .SYNOPSIS
        The Markdown of the job summary of a deployment of the Storyteller API.

    .DESCRIPTION
        The commit and the previous commit (linked to GitHub), the package's run, the time and each check of the
        deployment, the rollback's decision and its check, and the build's Sentry release: a link
        https://<organization>.sentry.io/releases/<release>/ with -SentryOrganization, the release name alone without.
        Returns the text and changes nothing; the check results may be the objects of Test-ApiDeployment or their JSON
        read back with ConvertFrom-Json.

    .PARAMETER Commit
        The deployed commit.

    .PARAMETER PreviousCommit
        The commit that ran before, empty when unknown.

    .PARAMETER Repository
        owner/name, for the links.

    .PARAMETER PackageRunId
        The run that holds the deployed package.

    .PARAMETER CheckResult
        The result of the check of the deployment; none when the deployment failed before it.

    .PARAMETER RollbackPlan
        The result of Get-ApiRollbackPlan, when the deployment or its check failed.

    .PARAMETER RollbackCheckResult
        The result of the check after the rollback.

    .PARAMETER SentryOrganization
        The slug of the Sentry organization, for the release link.

    .PARAMETER NotDeployed
        The job stopped before the deployment step.

    .EXAMPLE
        Format-ApiDeploymentSummary -Commit $commit -Repository akobr/mono.me -CheckResult $result >> $env:GITHUB_STEP_SUMMARY
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Commit,

        [AllowNull()]
        [AllowEmptyString()]
        [string] $PreviousCommit,

        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string] $Repository,

        [AllowNull()]
        [AllowEmptyString()]
        [string] $PackageRunId,

        [AllowNull()]
        [object] $CheckResult,

        [AllowNull()]
        [object] $RollbackPlan,

        [AllowNull()]
        [object] $RollbackCheckResult,

        [AllowNull()]
        [AllowEmptyString()]
        [string] $SentryOrganization,

        [switch] $NotDeployed
    )

    $commitText = Format-Commit $Commit $Repository
    $passed = $null -ne $CheckResult -and (Get-Field $CheckResult 'Passed') -eq $true
    $lines = [System.Collections.Generic.List[string]]::new()

    $lines.Add('## Storyteller API deployment')
    $lines.Add('')
    if ($passed) {
        $lines.Add("**Passed**: production runs $commitText and it passed the check.")
    }
    elseif ($null -ne $CheckResult) {
        $lines.Add("**Failed**: the check of $commitText failed. The run stays failed.")
    }
    elseif ($NotDeployed) {
        $lines.Add("**Not deployed**: the job stopped before the deployment of $commitText; production was not changed.")
    }
    else {
        $lines.Add("**Failed**: the deployment of $commitText failed before its check. The run stays failed.")
    }

    $lines.Add('')
    $lines.Add('| | |')
    $lines.Add('|---|---|')
    $lines.Add("| Commit | $commitText |")
    $previousText = if ($PreviousCommit) { Format-Commit $PreviousCommit $Repository } else { 'unknown (the running build did not report it)' }
    $lines.Add("| Previous commit | $previousText |")
    $packageText = if ($PackageRunId -match '^\d+$') { "[run $PackageRunId](https://github.com/$Repository/actions/runs/$PackageRunId)" } else { 'unknown' }
    $lines.Add("| Package | $packageText |")
    if ($null -ne $CheckResult) {
        $lines.Add("| Checked | $(Format-Time (Get-Field $CheckResult 'StartedAt')) to $(Format-Time (Get-Field $CheckResult 'FinishedAt')) |")
        $running = Get-Field $CheckResult 'RunningCommit'
        if ($running) {
            $lines.Add("| Running commit | $(Format-Commit $running $Repository) |")
        }

        $lines.Add("| Sentry release | $(Format-Release (Get-Field $CheckResult 'Release') $SentryOrganization) |")
    }

    if ($null -ne $CheckResult) {
        $lines.Add('')
        $lines.Add('### The check')
        $lines.Add('')
        foreach ($line in Format-CheckTable $CheckResult) {
            $lines.Add($line)
        }
    }

    if ($null -ne $RollbackPlan) {
        $action = Get-Field $RollbackPlan 'Action'
        $rollbackCommit = Get-Field $RollbackPlan 'Commit'
        $lines.Add('')
        $lines.Add('### The rollback')
        $lines.Add('')
        $lines.Add("Decision: **$(Format-Cell $action)**. $(Format-Cell (Get-Field $RollbackPlan 'Reason'))")

        if ($action -eq 'Redeploy') {
            $rollbackText = Format-Commit $rollbackCommit $Repository
            $lines.Add('')
            if ($null -eq $RollbackCheckResult) {
                $lines.Add("**The rollback to $rollbackText did not reach its check**: check production by hand (runbook, Rolling back the API).")
            }
            else {
                if ((Get-Field $RollbackCheckResult 'Passed') -eq $true) {
                    $lines.Add("**The previous build $rollbackText serves again.**")
                }
                else {
                    $lines.Add("**The rollback to $rollbackText failed its check**: check production by hand (runbook, Rolling back the API).")
                }

                $lines.Add('')
                $lines.Add('#### The check of the rollback')
                $lines.Add('')
                foreach ($line in Format-CheckTable $RollbackCheckResult) {
                    $lines.Add($line)
                }

                $lines.Add('')
                $lines.Add("Sentry release: $(Format-Release (Get-Field $RollbackCheckResult 'Release') $SentryOrganization)")
            }
        }
    }

    ($lines -join "`n") + "`n"
}

Export-ModuleMember -Function Get-ApiBuild, Find-ApiPackage, Test-ApiCommitSuperseded, Assert-ApiSmokeSetting, Test-ApiDeployment, Wait-ApiDeploymentEnd, Get-ApiRollbackPlan, Format-ApiDeploymentSummary
