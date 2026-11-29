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
    'Admin__UserIds','StudentApplications__EnableDraftRegistration',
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

    $adminId = [guid]::NewGuid().ToString()
    $env:Admin__UserIds = $adminId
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

    $route = '/api/v1/auth/register'
    $docsRoute = '/api/v1/auth/registration-documents'
    $password = 'synthetic-' + [guid]::NewGuid().ToString('N')
    $request = @{ email = 'normal@example.test'; displayName = 'Normal Test User'; password = $password }
    if ($Mode -ne 'Enabled') {
        $r = Post-Json $route $request
        Assert-Http "Normal registration blocked ($Mode)" $r.Code 503
        try {
            $res = Invoke-WebRequest -Uri ($script:baseUrl + $docsRoute) -UseBasicParsing -TimeoutSec 12
            $code = [int]$res.StatusCode
        } catch [System.Net.WebException] {
            $res = $_.Exception.Response
            if ($null -eq $res) { throw }
            try { $code = [int]$res.StatusCode } finally { $res.Close() }
        }
        Assert-Http "Normal documents blocked ($Mode)" $code 503
        Write-Host "NORMAL REGISTRATION GATE PASSED: $Mode" -ForegroundColor Green
        return
    }
    $docs = Invoke-RestMethod -Uri ($script:baseUrl + $docsRoute) -TimeoutSec 12
    if ($docs.isDraft -ne $true) { throw 'Missing draft marker.' }
    $r = Post-Json $route $request
    Assert-Http 'Legacy request without evidence rejected' $r.Code 400
    $request.privacyAcknowledged = $true
    $request.termsAccepted = $true
    $request.privacyNoticeVersion = $docs.privacyNotice.version
    $request.privacyNoticeSha256 = $docs.privacyNotice.sha256
    $request.termsVersion = $docs.terms.version
    $request.termsSha256 = $docs.terms.sha256
    foreach ($field in @('privacyAcknowledged','termsAccepted','privacyNoticeVersion','termsSha256')) {
        $bad = $request.Clone()
        if ($field -in @('privacyAcknowledged','termsAccepted')) { $bad[$field] = $false; $expected = 400 }
        else { $bad[$field] = 'invalid'; $expected = 409 }
        $r = Post-Json $route $bad
        Assert-Http "Normal registration invalid $field" $r.Code $expected
    }
    $accepted = Post-Json $route $request
    Assert-Http 'Normal registration with evidence' $accepted.Code 202
    if (($accepted.Body | ConvertFrom-Json).accessToken) { throw 'Unexpected JWT.' }
    $duplicate = $request.Clone()
    $duplicate.password = 'replacement-synthetic-password'
    $r = Post-Json $route $duplicate
    Assert-Http 'Duplicate normal registration' $r.Code 202
    if ($r.Body -cne $accepted.Body) { throw 'Duplicate response differs.' }
    $r = Post-Json '/api/v1/auth/token' @{ email = $request.email; password = $duplicate.password }
    Assert-Http 'Duplicate replacement password rejected' $r.Code 401
    $r = Post-Json '/api/v1/auth/token' @{ email = $request.email; password = $password }
    Assert-Http 'Normal original password login' $r.Code 200
    $normalToken = ($r.Body | ConvertFrom-Json).accessToken
    $admin = $request.Clone()
    $admin.email = 'admin@example.test'
    $admin.displayName = 'Synthetic Admin'
    $r = Post-Json $route $admin
    Assert-Http 'Admin fixture registration' $r.Code 202
    $dbPath = Join-Path $script:temp 'auth-smoke.db'
    if (-not (Test-Path -LiteralPath $dbPath -PathType Leaf)) { throw 'Disposable SQLite database missing.' }
    $python = @'
import sqlite3, sys
from pathlib import Path
p = Path(sys.argv[1]).resolve()
with sqlite3.connect(p.as_uri() + "?mode=rw", uri=True) as db:
    db.execute('PRAGMA foreign_keys=ON')
    db.execute('BEGIN')
    db.execute('PRAGMA defer_foreign_keys=ON')
    old = db.execute('SELECT Id FROM Users WHERE Email=?', ('admin@example.test',)).fetchone()[0]
    new = sys.argv[2].upper()
    assert db.execute('UPDATE Users SET Id=? WHERE Id=?', (new, old)).rowcount == 1
    assert db.execute('UPDATE RegistrationLegalAcceptances SET UserId=? WHERE UserId=?', (new, old)).rowcount == 1
    assert not db.execute('PRAGMA foreign_key_check').fetchall()
print('[OK] Synthetic admin fixture prepared')
'@
    $python | py -3 - $dbPath $adminId
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic admin preparation failed.' }
    $r = Post-Json '/api/v1/auth/token' @{ email = $admin.email; password = $password }
    Assert-Http 'Admin login' $r.Code 200
    $adminToken = ($r.Body | ConvertFrom-Json).accessToken
    $adminHeaders = @{ Authorization = "Bearer $adminToken" }
    $me = Invoke-RestMethod -Uri ($script:baseUrl + '/api/v1/admin/me') -Headers $adminHeaders -TimeoutSec 12
    if (-not $me.bootstrapAdministrator) { throw 'Admin fixture permission missing.' }
    function Direct-CreateCode([hashtable]$headers) {
        $payload = @{ studentNumber = '000123456'; email = 'bypass@example.test'; displayName = 'Synthetic Bypass'; password = $password }
        try {
            $res = Invoke-WebRequest -Uri ($script:baseUrl + '/api/v1/admin/students') -Method POST -Headers $headers -ContentType 'application/json' -Body (ConvertTo-Json $payload -Compress) -UseBasicParsing -TimeoutSec 12
            return [int]$res.StatusCode
        } catch [System.Net.WebException] {
            $res = $_.Exception.Response
            if ($null -eq $res) { throw }
            try { return [int]$res.StatusCode } finally { $res.Close() }
        }
    }
    Assert-Http 'Anonymous direct provisioning rejected' (Direct-CreateCode @{}) 401
    Assert-Http 'Normal direct provisioning rejected' (Direct-CreateCode @{ Authorization = "Bearer $normalToken" }) 403
    Assert-Http 'Admin direct provisioning retired' (Direct-CreateCode $adminHeaders) 410
    $python = @'
import sqlite3, sys
from pathlib import Path
with sqlite3.connect(Path(sys.argv[1]).resolve().as_uri()+"?mode=ro", uri=True) as db:
    db.row_factory = sqlite3.Row
    users = db.execute('SELECT Id, Email, StudentNumber FROM Users').fetchall()
    assert len(users) == 2 and all(u['StudentNumber'] is None for u in users)
    rows = db.execute('SELECT * FROM RegistrationLegalAcceptances').fetchall()
    assert len(rows) == 2
    assert {r['UserId'] for r in rows} == {u['Id'] for u in users}
    for r in rows:
        assert r['PrivacyNoticeVersion'] == r['TermsVersion'] == 'review-draft-v2'
        assert r['PrivacyNoticeSha256'] == sys.argv[2] and r['TermsSha256'] == sys.argv[3]
        assert r['PrivacyAcknowledgedAtUtc'] and r['TermsAcceptedAtUtc']
    assert db.execute('SELECT COUNT(*) FROM StudentApplications').fetchone()[0] == 0
    assert db.execute('PRAGMA integrity_check').fetchone()[0] == 'ok'
    assert not db.execute('PRAGMA foreign_key_check').fetchall()
print('[OK] Legal evidence persisted once per account; direct provisioning did not write')
'@
    $python | py -3 - $dbPath $docs.privacyNotice.sha256 $docs.terms.sha256
    if ($LASTEXITCODE -ne 0) { throw 'Persistence verification failed.' }
    Write-Host 'NORMAL REGISTRATION AND DIRECT PROVISIONING SECURITY PASSED' -ForegroundColor Green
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
