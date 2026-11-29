# Phase 5.2: disposable HTTP smoke test for auth throttling (Windows PowerShell 5.1).
# Random loopback port, synthetic accounts, and a separate temporary SQLite DB.
# No real PostgreSQL, user data, or existing project database is accessed.
param([string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$script:server = $null
$script:baseUrl = ''
$script:temp = Join-Path $(if (Test-Path 'D:\') { 'D:\' } else { [IO.Path]::GetTempPath() }) ('KayipEsya-AuthSmoke-' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $RepoRoot 'src\KayipEsya.Api'
$dll = Join-Path $project 'bin\Debug\net10.0\KayipEsya.Api.dll'
$variables = @('StudentApplications__EnableDraftRegistration','Database__Provider','ConnectionStrings__Default','Jwt__Secret',
    'ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','ASPNETCORE_URLS','Redis__Enabled',
    'RabbitMq__Enabled','LocalAi__Enabled','Elasticsearch__Enabled',
    'Observability__Enabled','PhotoStorage__Root')
$previous = @{}
foreach ($name in $variables) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
}
function Assert-Http([string]$name, [int]$actual, [int]$expected) {
    if ($actual -ne $expected) { throw "$name : expected HTTP $expected, got $actual" }
    Write-Host "[OK] $name : HTTP $actual" -ForegroundColor Green
}
. (Join-Path $PSScriptRoot 'RegistrationEvidenceFixture.ps1')
function Post-Json([string]$path, [object]$body) {
    if ($path -ceq '/api/v1/auth/register') {
        $body = Add-TestRegistrationEvidence $script:baseUrl $body
    }
    $data = ConvertTo-Json -InputObject $body -Compress -Depth 5
    try {
        $response = Invoke-WebRequest -Uri ($script:baseUrl + $path) -Method POST -ContentType 'application/json' -Body $data -UseBasicParsing -TimeoutSec 12
        return @{ Code = [int]$response.StatusCode; RetryAfter = $response.Headers['Retry-After']; Body = [string]$response.Content }
    }
    catch [System.Net.WebException] {
        $response = $_.Exception.Response
        if ($null -eq $response) { throw }
        try {
            return @{ Code = [int]$response.StatusCode; RetryAfter = $response.Headers['Retry-After']; Body = [string]$response.Content }
        }
        finally { $response.Close() }
    }
}
try {
    if (-not (Test-Path $dll)) {
        throw "API DLL not found. First run: dotnet build .\src\KayipEsya.Api\KayipEsya.Api.csproj"
    }
    New-Item -ItemType Directory -Force -Path $script:temp | Out-Null
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $bytes = New-Object byte[] 48
        $rng.GetBytes($bytes)
        $jwtSecret = [Convert]::ToBase64String($bytes)
    } finally { $rng.Dispose() }

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $port = $listener.LocalEndpoint.Port }
    finally { $listener.Stop() }
    $script:baseUrl = "http://127.0.0.1:$port"

    $settings = @{
        'Database__Provider' = 'Sqlite'
        'ConnectionStrings__Default' = ('Data Source=' + (Join-Path $script:temp 'auth-smoke.db'))
        'Jwt__Secret' = $jwtSecret
        'ASPNETCORE_ENVIRONMENT' = 'Development'
        'DOTNET_ENVIRONMENT' = 'Development'
        'StudentApplications__EnableDraftRegistration' = 'true'
        'ASPNETCORE_URLS' = $script:baseUrl
        'Redis__Enabled' = 'false'
        'RabbitMq__Enabled' = 'false'
        'LocalAi__Enabled' = 'false'
        'Elasticsearch__Enabled' = 'false'
        'Observability__Enabled' = 'false'
        'PhotoStorage__Root' = (Join-Path $script:temp 'photos')
    }
    foreach ($entry in $settings.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
    $stdout = Join-Path $script:temp 'api.stdout.log'
    $stderr = Join-Path $script:temp 'api.stderr.log'
    $script:server = Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList @('"' + $dll + '"', '--urls', $script:baseUrl) -WorkingDirectory $project -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr

    $ready = $false
    for ($i = 0; $i -lt 80; $i++) {
        if ($script:server.HasExited) { break }
        try {
            $health = Invoke-RestMethod -Uri ($script:baseUrl + '/health') -TimeoutSec 2
            if ($health.status -eq 'ok') { $ready = $true; break }
        } catch {}
        Start-Sleep -Milliseconds 250
    }
    if (-not $ready) {
        if (Test-Path $stderr) { Get-Content $stderr -Tail 20 }
        throw 'Temporary API failed health check'
    }
    Write-Host '[OK] Isolated API healthy; disposable SQLite database' -ForegroundColor Green

    $email = ('phase52-' + [guid]::NewGuid().ToString('N') + '@example.test')
    $password = ('synthetic-' + [guid]::NewGuid().ToString('N'))
    $account = @{ email = $email; password = $password; displayName = 'Sentetik Guvenlik Testi' }
    $registered = Post-Json '/api/v1/auth/register' $account
    Assert-Http 'new registration (neutral response)' $registered.Code 202
    $login = Post-Json '/api/v1/auth/token' @{ email = $email; password = $password }
    Assert-Http 'legitimate login' $login.Code 200
    $unknown = Post-Json '/api/v1/auth/token' @{ email = 'unknown@example.test'; password = $password }
    Assert-Http 'unknown account login' $unknown.Code 401

    $differentPassword = 'synthetic-other-password'
    $duplicate = Post-Json '/api/v1/auth/register' @{
        email = $email; password = $differentPassword; displayName = 'Different Synthetic Name'
    }
    Assert-Http 'existing registration neutral response' $duplicate.Code 202
    if ($registered.Body -cne $duplicate.Body -or $registered.Body -match '"id"|"displayName"') {
        throw 'Registration response reveals identity or email existence'
    }
    Write-Host '[OK] Registration has the same status and body for new/existing email' -ForegroundColor Green
    $stillValid = Post-Json '/api/v1/auth/token' @{ email = $email; password = $password }
    Assert-Http 'original password preserved' $stillValid.Code 200
    $invalid = Post-Json '/api/v1/auth/token' @{ email = $email; password = $differentPassword }
    Assert-Http 'duplicate registration does not replace password' $invalid.Code 401

    # The failed login with $differentPassword above has already consumed
    # one of the five per-account failure allowances.
    for ($i = 1; $i -le 4; $i++) {
        $wrong = Post-Json '/api/v1/auth/token' @{ email = $email; password = 'incorrect-synthetic-password' }
        Assert-Http "wrong password $i" $wrong.Code 401
    }
    $blocked = Post-Json '/api/v1/auth/token' @{ email = $email; password = 'incorrect-synthetic-password' }
    Assert-Http 'sixth incorrect login is throttled' $blocked.Code 429
    if ($blocked.RetryAfter -notmatch '^[0-9]+$' -or [int]$blocked.RetryAfter -lt 1) {
        throw '429 response missing positive Retry-After'
    }
    Write-Host '[OK] Retry-After is positive' -ForegroundColor Green

    for ($i = 1; $i -le 10; $i++) {
        $other = @{
            email = ('phase52-register-' + $i + '-' + [guid]::NewGuid().ToString('N') + '@example.test')
            password = $password
            displayName = 'Sentetik Kayit Testi'
        }
        $created = Post-Json '/api/v1/auth/register' $other
        Assert-Http "registration quota slot $i" $created.Code 202
    }
    $throttled = Post-Json '/api/v1/auth/register' @{
        email = ('phase52-overlimit-' + [guid]::NewGuid().ToString('N') + '@example.test')
        password = $password
        displayName = 'Sentetik Kayit Testi'
    }
    Assert-Http 'thirteenth registration attempt throttled' $throttled.Code 429
    if ($throttled.RetryAfter -notmatch '^[0-9]+$' -or [int]$throttled.RetryAfter -lt 1) {
        throw 'Registration 429 missing positive Retry-After'
    }
    Write-Host '[OK] Registration Retry-After is positive' -ForegroundColor Green
    Write-Host 'AUTH HTTP SMOKE PASSED; neutral registration verified. Email verification remains future work.' -ForegroundColor Cyan
}
finally {
    if ($null -ne $script:server) {
        try {
            if (-not $script:server.HasExited) {
                Stop-Process -Id $script:server.Id -Force -ErrorAction SilentlyContinue
                $null = $script:server.WaitForExit(5000)
            }
        } finally { $script:server.Dispose() }
    }
    foreach ($name in $variables) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
    if (Test-Path $script:temp) {
        Remove-Item $script:temp -Force -Recurse -ErrorAction SilentlyContinue
    }
}
