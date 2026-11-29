# Phase 5.2: disposable HTTP smoke test for auth throttling (Windows PowerShell 5.1).
# Random loopback port, synthetic accounts, and a separate temporary SQLite DB.
# No real PostgreSQL, user data, or existing project database is accessed.
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [ValidateSet('Enabled','Disabled','Production')]
    [string]$Mode = 'Enabled'
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$script:server = $null
$script:baseUrl = ''
$script:temp = Join-Path $(if (Test-Path 'D:\') { 'D:\' } else { [IO.Path]::GetTempPath() }) ('KayipEsya-AuthSmoke-' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $RepoRoot 'src\KayipEsya.Api'
$dll = Join-Path $project 'bin\Debug\net10.0\KayipEsya.Api.dll'
$variables = @('Database__Provider','ConnectionStrings__Default','Jwt__Secret',
    'ASPNETCORE_ENVIRONMENT','DOTNET_ENVIRONMENT','ASPNETCORE_URLS','Redis__Enabled',
    'RabbitMq__Enabled','LocalAi__Enabled','Elasticsearch__Enabled',
    'Observability__Enabled','PhotoStorage__Root',
    'StudentApplications__EnableDraftRegistration',
    'Database__ApplyPostgresMigrationsOnStartup',
    'ConnectionStrings__Postgres')
$previous = @{}
foreach ($name in $variables) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
}
function Assert-Http([string]$name, [int]$actual, [int]$expected) {
    if ($actual -ne $expected) { throw "$name : expected HTTP $expected, got $actual" }
    Write-Host "[OK] $name : HTTP $actual" -ForegroundColor Green
}
function Post-Json([string]$path, [object]$body) {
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
    $env:Database__ApplyPostgresMigrationsOnStartup = 'false'

    $env:ConnectionStrings__Postgres =
        'Host=127.0.0.1;Port=1;Database=isolated;Username=test;Password=test'

    $env:StudentApplications__EnableDraftRegistration =
        $(if ($Mode -eq 'Disabled') { 'false' } else { 'true' })

    if ($Mode -eq 'Production') {
        $env:ASPNETCORE_ENVIRONMENT = 'Production'
        $env:DOTNET_ENVIRONMENT = 'Production'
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

    $route = '/api/v1/auth/student-register'
    $docsRoute = '/api/v1/auth/student-registration-documents'

    $password = 'synthetic-' + [guid]::NewGuid().ToString('N')

    $request = @{
        studentNumber = '000123456'
        email = 'student@example.test'
        displayName = 'Synthetic Student'
        password = $password
        privacyAcknowledged = $true
        termsAccepted = $true
        privacyNoticeVersion = ''
        privacyNoticeSha256 = ''
        termsVersion = ''
        termsSha256 = ''
    }

    try {
        $response = Invoke-WebRequest `
            -Uri ($script:baseUrl + $docsRoute) `
            -UseBasicParsing -TimeoutSec 12

        $docsCode = [int]$response.StatusCode
        $docsBody = $response.Content
    }
    catch [System.Net.WebException] {
        $response = $_.Exception.Response

        if ($null -eq $response) { throw }

        try {
            $docsCode = [int]$response.StatusCode
        }
        finally {
            $response.Close()
        }
    }

    if ($Mode -ne 'Enabled') {
        Assert-Http "Documents blocked ($Mode)" $docsCode 503

        $r = Post-Json $route $request

        Assert-Http "Registration blocked ($Mode)" $r.Code 503

        Write-Host "REGISTRATION GATE PASSED: $Mode" `
            -ForegroundColor Green

        return
    }

    Assert-Http 'Registration documents' $docsCode 200

    $docs = $docsBody | ConvertFrom-Json

    if ($docs.isDraft -ne $true) {
        throw 'Draft document marker missing.'
    }

    function Get-TextHash([string]$value) {
        $sha = [Security.Cryptography.SHA256]::Create()

        try {
            return [BitConverter]::ToString(
                $sha.ComputeHash(
                    [Text.Encoding]::UTF8.GetBytes($value)
                )
            ).Replace('-','').ToLowerInvariant()
        }
        finally {
            $sha.Dispose()
        }
    }

    if ((Get-TextHash $docs.privacyNotice.text) -cne
        $docs.privacyNotice.sha256) {
        throw 'Privacy document hash mismatch.'
    }

    if ((Get-TextHash $docs.terms.text) -cne
        $docs.terms.sha256) {
        throw 'Terms document hash mismatch.'
    }

    Write-Host '[OK] Document hashes verified' `
        -ForegroundColor Green

    $request.privacyNoticeVersion = $docs.privacyNotice.version
    $request.privacyNoticeSha256 = $docs.privacyNotice.sha256
    $request.termsVersion = $docs.terms.version
    $request.termsSha256 = $docs.terms.sha256

    # Registration quota request 1.
    $r = Post-Json '/api/v1/auth/register' @{
        email = 'normal@example.test'
        displayName = 'Normal Test User'
        privacyAcknowledged = $true
        termsAccepted = $true
        privacyNoticeVersion = $docs.privacyNotice.version
        privacyNoticeSha256 = $docs.privacyNotice.sha256
        termsVersion = $docs.terms.version
        termsSha256 = $docs.terms.sha256
        password = $password
    }

    Assert-Http 'Existing normal registration' $r.Code 202

    function Test-Registration(
        [string]$label,
        [string]$field,
        $value,
        [int]$expected
    ) {
        $candidate = $request.Clone()
        $candidate[$field] = $value

        $r = Post-Json $route $candidate

        Assert-Http $label $r.Code $expected

        return $r
    }

    # Registration quota requests 2-7.
    $null = Test-Registration `
        'Privacy acknowledgement required' `
        'privacyAcknowledged' $false 400

    $null = Test-Registration `
        'Membership terms required' `
        'termsAccepted' $false 400

    $null = Test-Registration `
        'Outdated privacy version rejected' `
        'privacyNoticeVersion' 'outdated' 409

    $null = Test-Registration `
        'Tampered terms hash rejected' `
        'termsSha256' ('0' * 64) 409

    $null = Test-Registration `
        'Invalid student number rejected' `
        'studentNumber' 'invalid' 400

    $null = Test-Registration `
        'Invalid email rejected' `
        'email' 'invalid' 400

    # Registration quota request 8.
    $accepted = Post-Json $route $request

    Assert-Http 'Valid student application' $accepted.Code 202

    $publicBody = $accepted.Body | ConvertFrom-Json

    if ($publicBody.accessToken) {
        throw 'Pending applicant received an access token.'
    }

    Write-Host '[OK] No JWT issued during application' `
        -ForegroundColor Green

    # Registration quota requests 9-11.
    $r = Test-Registration `
        'Duplicate student number' `
        'email' 'other@example.test' 202

    if ($r.Body -cne $accepted.Body) {
        throw 'Duplicate student response differs.'
    }

    $r = Test-Registration `
        'Duplicate student email' `
        'studentNumber' '000999999' 202

    if ($r.Body -cne $accepted.Body) {
        throw 'Duplicate email response differs.'
    }

    $r = Test-Registration `
        'Existing account email' `
        'email' 'normal@example.test' 202

    if ($r.Body -cne $accepted.Body) {
        throw 'Existing account response differs.'
    }

    # Registration quota request 12.
    $r = Test-Registration `
        'Duplicate cannot replace password' `
        'password' 'replacement-synthetic-password' 202

    if ($r.Body -cne $accepted.Body) {
        throw 'Duplicate response differs.'
    }

    # Registration quota request 13.
    $r = Post-Json '/api/v1/auth/register' @{
        email = 'quota@example.test'
        displayName = 'Quota Test User'
        password = $password
    }

    Assert-Http 'Shared registration quota' $r.Code 429

    if ($r.RetryAfter -notmatch '^[0-9]+$' -or
        [int]$r.RetryAfter -lt 1) {
        throw 'Registration Retry-After missing.'
    }

    $r = Post-Json '/api/v1/auth/student-token' @{
        studentNumber = $request.studentNumber
        password = $password
    }

    Assert-Http 'Pending student login rejected' $r.Code 401

    $r = Post-Json '/api/v1/auth/token' @{
        email = $request.email
        password = $password
    }

    Assert-Http 'Pending student email login rejected' $r.Code 401

    $r = Post-Json '/api/v1/auth/token' @{
        email = 'normal@example.test'
        password = $password
    }

    Assert-Http 'Normal account remains available' $r.Code 200

    $dbPath = Join-Path $script:temp 'auth-smoke.db'

    if (-not (Test-Path $dbPath -PathType Leaf)) {
        throw 'Disposable database missing.'
    }

    $python = @"
import sqlite3
import sys
import base64
from pathlib import Path

path = Path(sys.argv[1]).resolve()
uri = path.as_uri() + "?mode=ro"

with sqlite3.connect(uri, uri=True) as db:
    db.row_factory = sqlite3.Row

    applications = db.execute(
        'SELECT * FROM "StudentApplications"'
    ).fetchall()

    assert len(applications) == 1
    row = applications[0]

    assert row["StudentNumber"] == "000123456"
    assert row["Email"] == "student@example.test"
    assert row["DisplayName"] == "Synthetic Student"
    assert row["Status"] == 0

    assert row["ApprovedUserId"] is None
    assert row["ReviewedAtUtc"] is None
    assert row["ReviewedByUserId"] is None

    password_hash = row["PasswordHash"]
    decoded = base64.b64decode(password_hash, validate=True)

    assert len(decoded) > 32
    assert decoded[0] == 1

    assert row["PrivacyNoticeVersion"] == "review-draft-v2"
    assert row["TermsVersion"] == "review-draft-v2"

    assert row["PrivacyNoticeSha256"] == sys.argv[2]
    assert row["TermsSha256"] == sys.argv[3]

    assert row["PrivacyAcknowledgedAtUtc"]
    assert row["TermsAcceptedAtUtc"]

    assert db.execute(
        'SELECT COUNT(*) FROM "Users"'
    ).fetchone()[0] == 1

    assert db.execute(
        'SELECT COUNT(*) FROM "RegistrationLegalAcceptances"'
    ).fetchone()[0] == 1

    assert db.execute(
        'PRAGMA integrity_check'
    ).fetchone()[0] == "ok"

print("[OK] Exactly one pending application")
print("[OK] ASP.NET password hash format verified")
print("[OK] Legal document evidence persisted")
print("[OK] No student user account created")
print("[OK] Database integrity verified")
"@

    $python | py -3 - $dbPath `
        $docs.privacyNotice.sha256 `
        $docs.terms.sha256

    if ($LASTEXITCODE -ne 0) {
        throw 'Student application persistence check failed.'
    }

    Write-Host 'STUDENT REGISTRATION HTTP SMOKE PASSED' `
        -ForegroundColor Green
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
