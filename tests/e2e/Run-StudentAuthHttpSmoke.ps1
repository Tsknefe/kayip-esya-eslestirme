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

    $password = 'synthetic-' + [guid]::NewGuid().ToString('N')
    $normalEmail = 'normal@example.test'
    $studentEmail = 'student@example.test'
    $studentNumber = '000123456'

    $normal = Post-Json '/api/v1/auth/register' @{
        email = $normalEmail
        password = $password
        displayName = 'Normal Test User'
    }

    Assert-Http 'Normal registration' $normal.Code 202

    $student = Post-Json '/api/v1/auth/register' @{
        email = $studentEmail
        password = $password
        displayName = 'Synthetic Student'
    }

    Assert-Http 'Synthetic student preparation' $student.Code 202

    $dbPath = Join-Path $script:temp 'auth-smoke.db'

    if (-not (Test-Path $dbPath -PathType Leaf)) {
        throw 'Disposable database not found.'
    }

    $python = @"
import sqlite3
import sys

with sqlite3.connect(sys.argv[1]) as db:
    result = db.execute(
        'UPDATE Users SET StudentNumber = ? WHERE Email = ?',
        (sys.argv[2], sys.argv[3])
    )
    assert result.rowcount == 1

    try:
        db.execute(
            'UPDATE Users SET StudentNumber = ? WHERE Email = ?',
            (sys.argv[2], sys.argv[4])
        )
    except sqlite3.IntegrityError:
        pass
    else:
        raise RuntimeError('Duplicate student number accepted')

print('[OK] Student number uniqueness verified')
"@

    $python | py -3 - $dbPath $studentNumber $studentEmail $normalEmail

    if ($LASTEXITCODE -ne 0) {
        throw 'Synthetic student seed failed.'
    }

    $r = Post-Json '/api/v1/auth/token' @{
        email = $normalEmail
        password = $password
    }

    Assert-Http 'Normal email login' $r.Code 200

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $studentNumber
        password = $password
    }

    Assert-Http 'Student number login' $r.Code 200

    $token = ($r.Body | ConvertFrom-Json).accessToken

    if ([string]::IsNullOrWhiteSpace($token)) {
        throw 'Student JWT missing.'
    }

    $me = Invoke-RestMethod `
        -Uri ($script:baseUrl + '/api/v1/auth/me') `
        -Headers @{ Authorization = "Bearer $token" } `
        -TimeoutSec 12

    if ($me.email -ne $studentEmail) {
        throw 'Incorrect student identity.'
    }

    Write-Host '[OK] Student JWT identity verified' -ForegroundColor Green

    $r = Post-Json '/api/v1/auth/token' @{
        email = $studentEmail
        password = $password
    }

    Assert-Http 'Student email login rejected' $r.Code 401

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = '123456'
        password = $password
    }

    Assert-Http 'Leading zeros preserved' $r.Code 401

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $normalEmail
        password = $password
    }

    Assert-Http 'Email rejected in student login' $r.Code 401

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = '999999999'
        password = $password
    }

    Assert-Http 'Unknown student rejected' $r.Code 401

    for ($i = 1; $i -le 5; $i++) {
        $r = Post-Json '/api/v1/auth/student-token' @{
            studentNumber = $studentNumber
            password = 'incorrect-password'
        }

        Assert-Http "Wrong student password $i" $r.Code 401
    }

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $studentNumber
        password = $password
    }

    Assert-Http 'Student login throttled' $r.Code 429

    if ($r.RetryAfter -notmatch '^[0-9]+$' -or [int]$r.RetryAfter -lt 1) {
        throw 'Student Retry-After missing.'
    }

    $r = Post-Json '/api/v1/auth/token' @{
        email = $normalEmail
        password = $password
    }

    Assert-Http 'Normal login remains available' $r.Code 200

    Write-Host 'STUDENT AUTH HTTP SMOKE PASSED' -ForegroundColor Green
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
